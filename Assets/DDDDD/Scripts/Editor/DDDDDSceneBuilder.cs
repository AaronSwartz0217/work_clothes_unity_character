using System;
using System.IO;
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

        [InitializeOnLoadMethod]
        static void InstallWatcher()
        {
            EditorApplication.update -= Watch;
            EditorApplication.update += Watch;
        }

        static void Watch()
        {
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

            GameObject controller = new GameObject("DDDDD_换装控制器");
            var demo = controller.AddComponent<DDDDDFiveObjectWardrobeDemo>();
            demo.Configure(
                Load("初始_BODY_主体"), Load("初始_GL_左手"), Load("初始_GR_右手"),
                Load("初始_SL_左鞋"), Load("初始_SR_右鞋"),
                Load("久经沙场_BODY_主体"), Load("久经沙场_GL_左手"), Load("久经沙场_GR_右手"),
                Load("久经沙场_SL_左鞋"), Load("久经沙场_SR_右鞋"),
                EnsureMaterial("初始", Root + "/Textures/初始_basecolor.jpg"),
                EnsureMaterial("久经沙场", Root + "/Textures/久经沙场_basecolor.jpg"));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground_保留地面";
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(3f, 1f, 3f);

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            camera.transform.position = new Vector3(0f, 1.05f, -2.10f);
            camera.transform.LookAt(new Vector3(0f, 1.05f, 0f));
            camera.fieldOfView = 38f;
            camera.clearFlags = CameraClearFlags.Skybox;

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
            Selection.activeGameObject = controller;
            Debug.Log("DDDDD_BUILD_PASS scene=" + ScenePath);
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
