using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DDDDD.Wardrobe;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DDDDD.Wardrobe.Editor
{
    public static class DDDDDSevenPartSceneBuilder
    {
        const string Root = "Assets/DDDDD";
        const string Sources = Root + "/SourceModels";
        const string Scenes = Root + "/Scenes";
        const string Materials = Root + "/Materials";
        const string ScenePath = Scenes + "/DDDDD_七组件五槽位换装测试.unity";
        const string BuildMarker = Root + "/BuildSeven.once";
        const string RunMarker = Root + "/RunSeven.once";
        const string ScanMarker = Root + "/ScanSeven.once";
        const string BatchMarker = Root + "/BatchSeven.once";
        const string ControllerPath = "Assets/CCCCC/CharacterController/SimpleLocomotion.controller";

        static Queue<string> batchCodes;
        static List<string> batchResults;
        static string batchActiveCode;

        static readonly string[] NewModels =
        {
            "初始_H_头部", "初始_T_上衣", "初始_GL_左手套", "初始_GR_右手套",
            "初始_P_裤子", "初始_SL_左鞋", "初始_SR_右鞋",
            "久经沙场_H_头部", "久经沙场_T_上衣", "久经沙场_GL_左手套", "久经沙场_GR_右手套",
            "久经沙场_P_裤子", "久经沙场_SL_左鞋", "久经沙场_SR_右鞋",
        };

        [InitializeOnLoadMethod]
        static void InstallWatcher()
        {
            EditorApplication.update -= Watch;
            EditorApplication.update += Watch;
        }

        static void Watch()
        {
            if (EditorApplication.isPlaying)
            {
                if (File.Exists(Absolute(BatchMarker)) && batchCodes == null)
                {
                    AssetDatabase.DeleteAsset(BatchMarker);
                    batchCodes = new Queue<string>(
                        from h in new[] { 1, 2 }
                        from t in new[] { 1, 2 }
                        from g in new[] { 1, 2 }
                        from p in new[] { 1, 2 }
                        from s in new[] { 1, 2 }
                        select $"{h}{t}{g}{p}{s}");
                    batchResults = new List<string>
                    {
                        "DDDDD 32-combination validation",
                        "Date: 2026-09-10",
                        "Code\tResult"
                    };
                    batchActiveCode = null;
                    Debug.Log("DDDDD_BATCH_BEGIN count=32");
                }
                if (batchCodes != null)
                {
                    DDDDDSevenPartWardrobeDemo demo = UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeDemo>();
                    if (demo != null && batchActiveCode != null && !demo.IsBuilding)
                    {
                        bool passed = demo.CurrentCode == batchActiveCode && demo.LastReport != null;
                        batchResults.Add(batchActiveCode + "\t" + (passed ? "PASS\t" + demo.LastReport : "FAIL\t" + demo.Status));
                        Debug.Log("DDDDD_BATCH_ITEM " + batchActiveCode + " " + (passed ? "PASS" : "FAIL"));
                        batchActiveCode = null;
                    }
                    if (demo != null && batchActiveCode == null && !demo.IsBuilding && batchCodes.Count > 0)
                    {
                        batchActiveCode = batchCodes.Dequeue();
                        demo.Apply(batchActiveCode[0] - '0', batchActiveCode[1] - '0',
                            batchActiveCode[2] - '0', batchActiveCode[3] - '0', batchActiveCode[4] - '0');
                    }
                    if (batchActiveCode == null && batchCodes.Count == 0)
                    {
                        string reportPath = Absolute(Root + "/Validation/2026-09-10_DDDDD_32组合测试.tsv");
                        File.WriteAllLines(reportPath, batchResults);
                        Debug.Log("DDDDD_BATCH_PASS count=" + (batchResults.Count - 3) + " path=" + reportPath);
                        batchCodes = null;
                        batchResults = null;
                        AssetDatabase.Refresh();
                    }
                    return;
                }
                foreach (string code in new[] { "11111", "22222", "22212", "12121" })
                {
                    string marker = Root + "/Apply" + code + ".once";
                    if (!File.Exists(Absolute(marker))) continue;
                    AssetDatabase.DeleteAsset(marker);
                    DDDDDSevenPartWardrobeDemo demo = UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeDemo>();
                    if (demo == null)
                    {
                        Debug.LogError("DDDDD_AUTOMATION_APPLY_FAIL missing demo code=" + code);
                        return;
                    }
                    demo.Apply(code[0] - '0', code[1] - '0', code[2] - '0', code[3] - '0', code[4] - '0');
                    Debug.Log("DDDDD_AUTOMATION_APPLY_BEGIN code=" + code);
                    return;
                }
                string captureMarker = Root + "/CaptureSeven.once";
                if (File.Exists(Absolute(captureMarker)))
                {
                    AssetDatabase.DeleteAsset(captureMarker);
                    DDDDDSevenPartWardrobeDemo demo = UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeDemo>();
                    string code = demo == null ? "unknown" : demo.CurrentCode;
                    PrepareValidationCamera();
                    string path = Absolute(Root + "/Validation/2026-09-10_" + code + ".png");
                    ScreenCapture.CaptureScreenshot(path, 1);
                    Debug.Log("DDDDD_AUTOMATION_CAPTURE path=" + path);
                    return;
                }
            }
            if (File.Exists(Absolute(ScanMarker)) && !EditorApplication.isCompiling &&
                !EditorApplication.isUpdating)
            {
                AssetDatabase.DeleteAsset(ScanMarker);
                ScanImportedMeshes();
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
            if (!File.Exists(Absolute(BuildMarker)) || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            AssetDatabase.DeleteAsset(BuildMarker);
            Build();
        }

        static void PrepareValidationCamera()
        {
            Camera camera = Camera.main;
            if (camera == null) return;
            DDDDDTopDownCameraFollow follow = camera.GetComponent<DDDDDTopDownCameraFollow>();
            if (follow != null) follow.enabled = false;

            SkinnedMeshRenderer[] renderers = UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>();
            if (renderers.Length == 0) return;
            DDDDDSevenPartWardrobeDemo demo = UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeDemo>();
            if (demo != null && demo.transform.parent != null)
                demo.transform.parent.rotation = Quaternion.identity;
            Bounds bounds = renderers[0].bounds;
            for (int index = 1; index < renderers.Length; index++)
                bounds.Encapsulate(renderers[index].bounds);

            camera.fieldOfView = 34f;
            float distance = Mathf.Max(1.8f,
                bounds.extents.y / Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.12f);
            // Mixamo exports used by DDDDD face world +Z in their rest pose.
            camera.transform.position = bounds.center + Vector3.forward * distance;
            camera.transform.LookAt(bounds.center + Vector3.up * bounds.extents.y * 0.03f);
        }

        [MenuItem("Tools/DDDDD/重建七组件五槽位测试场景")]
        public static void Build()
        {
            Directory.CreateDirectory(Absolute(Scenes));
            Directory.CreateDirectory(Absolute(Materials));
            AssetDatabase.Refresh();
            foreach (string model in NewModels)
                ConfigureImporter(Sources + "/" + model + ".fbx");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject player = new GameObject("PlayerRoot_DDDDD_SevenPart");
            CharacterController characterController = player.AddComponent<CharacterController>();
            characterController.height = 1.55f;
            characterController.radius = 0.24f;
            characterController.center = new Vector3(0f, 0.775f, 0f);
            characterController.stepOffset = 0.3f;

            GameObject visual = new GameObject("CharacterVisual_DDDDD_SevenPart");
            visual.transform.SetParent(player.transform, false);
            DDDDDSevenPartWardrobeDemo demo = visual.AddComponent<DDDDDSevenPartWardrobeDemo>();
            Material initialMaterial = EnsureMaterial("初始", Root + "/Textures/初始_basecolor.jpg");
            Material veteranMaterial = EnsureMaterial("久经沙场", Root + "/Textures/久经沙场_basecolor.jpg");
            var initial = Outfit("初始", initialMaterial);
            var veteran = Outfit("久经沙场", veteranMaterial);
            demo.Configure(initial.top, initial, veteran,
                AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground_保留地面";
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(4f, 1f, 4f);
            Material groundMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            groundMaterial.color = new Color(0.16f, 0.17f, 0.19f, 1f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            camera.fieldOfView = 46f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.14f, 0.18f, 1f);
            DDDDDTopDownCameraFollow cameraFollow = cameraObject.AddComponent<DDDDDTopDownCameraFollow>();
            cameraFollow.Configure(player.transform);

            DDDDDPlayerController movement = player.AddComponent<DDDDDPlayerController>();
            movement.Configure(camera.transform);

            GameObject key = new GameObject("Directional Light_Key");
            Light keyLight = key.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.35f;
            key.transform.rotation = Quaternion.Euler(42f, -28f, 0f);
            GameObject fill = new GameObject("Directional Light_Fill");
            Light fillLight = fill.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.intensity = 0.45f;
            fill.transform.rotation = Quaternion.Euler(25f, 150f, 0f);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Selection.activeGameObject = player;
            Debug.Log("DDDDD_SEVEN_BUILD_PASS scene=" + ScenePath + " models=" + NewModels.Length);
        }

        [MenuItem("Tools/DDDDD/扫描七组件UV2接缝数据")]
        public static void ScanImportedMeshes()
        {
            foreach (string modelName in NewModels)
            {
                GameObject prefab = Load(modelName);
                SkinnedMeshRenderer renderer = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (renderer == null || renderer.sharedMesh == null)
                {
                    Debug.LogError("DDDDD_UV2_SCAN missing renderer " + modelName);
                    continue;
                }
                Mesh mesh = renderer.sharedMesh;
                var uv2 = new List<Vector2>();
                mesh.GetUVs(1, uv2);
                var byRole = new Dictionary<int, HashSet<int>>();
                foreach (Vector2 value in uv2)
                {
                    int role = Mathf.RoundToInt(value.x);
                    int id = Mathf.RoundToInt(value.y);
                    if (role < 1 || role > 12 || id < 1) continue;
                    if (!byRole.TryGetValue(role, out HashSet<int> ids))
                        byRole.Add(role, ids = new HashSet<int>());
                    ids.Add(id);
                }
                string summary = string.Join("; ", byRole.OrderBy(item => item.Key)
                    .Select(item => $"R{item.Key}:count={item.Value.Count},min={item.Value.Min()},max={item.Value.Max()},missing={string.Join(",", Enumerable.Range(1, item.Value.Max()).Where(id => !item.Value.Contains(id)).Take(12))}"));
                Debug.Log($"DDDDD_UV2_SCAN {modelName} vertices={mesh.vertexCount} uv2={uv2.Count} {summary}");
            }
        }

        static DDDDDSevenPartWardrobeDemo.Outfit Outfit(string prefix, Material material)
        {
            return new DDDDDSevenPartWardrobeDemo.Outfit
            {
                displayName = prefix,
                head = Load(prefix + "_H_头部"),
                top = Load(prefix + "_T_上衣"),
                gloveLeft = Load(prefix + "_GL_左手套"),
                gloveRight = Load(prefix + "_GR_右手套"),
                pants = Load(prefix + "_P_裤子"),
                shoeLeft = Load(prefix + "_SL_左鞋"),
                shoeRight = Load(prefix + "_SR_右鞋"),
                material = material,
            };
        }

        static GameObject Load(string name)
        {
            string path = Sources + "/" + name + ".fbx";
            return AssetDatabase.LoadAssetAtPath<GameObject>(path) ??
                   throw new InvalidOperationException("找不到 DDDDD 七组件模型：" + path);
        }

        static void ConfigureImporter(string path)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) throw new InvalidOperationException("找不到模型导入器：" + path);
            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.importAnimation = false;
            importer.isReadable = true;
            importer.weldVertices = false;
            importer.optimizeMeshPolygons = false;
            importer.optimizeMeshVertices = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.preserveHierarchy = true;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.humanDescription = BuildHumanDescription(path);
            importer.SaveAndReimport();
        }

        static HumanDescription BuildHumanDescription(string path)
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path) ??
                               throw new InvalidOperationException("无法读取骨架：" + path);
            Transform[] transforms = model.GetComponentsInChildren<Transform>(true);
            var byKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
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
            };
            var human = new List<HumanBone>();
            for (int index = 0; index < map.GetLength(0); index++)
            {
                if (!byKey.TryGetValue(map[index, 1], out string boneName)) continue;
                human.Add(new HumanBone
                {
                    humanName = map[index, 0],
                    boneName = boneName,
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

        static Material EnsureMaterial(string name, string texturePath)
        {
            string path = Materials + "/" + name + ".mat";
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
