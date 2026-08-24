#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Wasteland.Wardrobe.Editor
{
    [InitializeOnLoad]
    static class WardrobeBatchScriptAutoRunner
    {
        const string Marker = "Assets/h换装系统/脚本流程/运行一次.txt";

        static WardrobeBatchScriptAutoRunner()
        {
            EditorApplication.delayCall += TryRun;
        }

        [UnityEditor.Callbacks.DidReloadScripts]
        static void AfterScriptsReloaded()
        {
            EditorApplication.delayCall += TryRun;
        }

        static void TryRun()
        {
            if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), Marker))) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.delayCall += TryRun;
                return;
            }
            AssetDatabase.DeleteAsset(Marker); // Delete first so an exception cannot cause a run loop.
            try { WardrobeBatchScript.RunAll(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }

    /// <summary>
    /// Script entry point for the three-part wardrobe pipeline.
    /// This does not replace the editor windows; it calls the same build engine used by them.
    /// It may be run from the Unity menu or with -executeMethod.
    /// </summary>
    public static class WardrobeBatchScript
    {
        const float StandardImportScale = 1.85f;
        const string SourceFolder = "Assets/h换装系统/gp用来测试了/02_导出/人工四接口v08完整角色";
        const string HumanFbx = SourceFolder + "/人_Neck24_Waist72三段.fbx";
        const string VeteranFbx = SourceFolder + "/久经沙场_Neck24_Waist72三段.fbx";
        const string PreparedFolder = "Assets/h换装系统/脚本流程/六个模型";
        const string OutputFolder = "Assets/h换装系统/脚本流程/输出";
        const string ReportPath = "Assets/h换装系统/脚本流程/脚本执行报告.txt";
        const string SceneFolder = "Assets/h换装系统/脚本流程/场景";
        const string ScenePath = SceneFolder + "/换装测试场景.unity";
        const string OutputPrefabPath = OutputFolder + "/人头_久经沙场中_人下_脚本生成完整人物.prefab";

        [MenuItem("Tools/Wasteland Wardrobe/脚本流程/1 准备六个模型")]
        public static void PrepareSixModels()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            EnsureHumanoid(HumanFbx);
            EnsureHumanoid(VeteranFbx);
            EnsureCleanFolder(PreparedFolder);

            var records = new List<string>();
            PrepareSet(HumanFbx, "人", records);
            PrepareSet(VeteranFbx, "久经沙场", records);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if (records.Count != 6) throw new InvalidOperationException("Expected six prepared parts, got " + records.Count);
            WriteReport(new[] { "PREPARE: PASS", "Prepared parts: 6" }.Concat(records));
            Debug.Log("Wardrobe script prepared six models.\n" + string.Join("\n", records));
        }

        [MenuItem("Tools/Wasteland Wardrobe/脚本流程/2 生成测试人物")]
        public static void BuildTestCharacter()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var subject = LoadRequired<GameObject>(HumanFbx);
            var source = LoadRequired<GameObject>(VeteranFbx);
            EnsureCleanFolder(OutputFolder);

            var subjectParts = ChimeraBuildEngine.CollectParts(subject);
            var sourceParts = ChimeraBuildEngine.CollectParts(source);
            var selections = new[]
            {
                Pick(subjectParts, CharacterPart.Head),
                Pick(sourceParts, CharacterPart.UpperBody),
                Pick(subjectParts, CharacterPart.LowerBody)
            };

            var settings = new SeamWeldSettings
            {
                enabled = true,
                weldNeck = true,
                weldWaist = true,
                maximumSnapDistance = .0925f,
                requireComplete24PointNeck = true,
                requireComplete72PointWaist = true
            };

            GameObject result = null;
            try
            {
                result = ChimeraBuildEngine.BuildComposite(subject, selections,
                    ChimeraRetargetMode.DirectBoneRedirect, out string buildReport, settings,
                    combineToSingleMesh: true);

                var animator = result.GetComponentInChildren<Animator>(true) ?? result.AddComponent<Animator>();
                animator.avatar = ChimeraBuildEngine.FindHumanAvatar(subject);
                if (animator.avatar == null || !animator.avatar.isHuman)
                    throw new InvalidOperationException("The subject Humanoid Avatar is missing or invalid.");

                var renderers = result.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (renderers.Length != 1) throw new InvalidOperationException("Expected one final renderer, got " + renderers.Length);
                var renderer = renderers[0];
                if (renderer.sharedMesh == null || renderer.sharedMesh.bindposes.Length != renderer.bones.Length)
                    throw new InvalidOperationException("Final mesh bindposes do not match its bone array.");
                if (renderer.bones.Any(x => x == null))
                    throw new InvalidOperationException("Final renderer contains null bone references.");

                string prefabPath = ChimeraBuildEngine.SaveAssets(result, OutputFolder,
                    "人头_久经沙场中_人下_脚本生成完整人物");
                string validation = ChimeraBuildEngine.ValidateAndRepairSavedPrefab(prefabPath);
                WriteReport(new[]
                {
                    "BUILD: PASS",
                    "Input: 人上/中/下 + 久经沙场上/中/下",
                    "Combination: 人上 + 久经沙场中 + 人下",
                    "Output: " + prefabPath,
                    "Renderer count: 1",
                    "Vertices: " + renderer.sharedMesh.vertexCount,
                    "Submeshes: " + renderer.sharedMesh.subMeshCount,
                    "Materials: " + renderer.sharedMaterials.Length,
                    "Bones: " + renderer.bones.Length,
                    "Bindposes: " + renderer.sharedMesh.bindposes.Length,
                    validation,
                    "",
                    buildReport
                });
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Debug.Log("Wardrobe script build passed: " + prefabPath);
            }
            finally
            {
                if (result != null) UnityEngine.Object.DestroyImmediate(result);
            }
        }

        [MenuItem("Tools/Wasteland Wardrobe/脚本流程/一键准备并生成")]
        public static void RunAll()
        {
            try
            {
                PrepareSixModels();
                BuildTestCharacter();
                CreateWardrobeScene();
                WardrobeRuntimeSceneSetup.ConfigureScene();
                Debug.Log("Wardrobe batch script: PASS");
            }
            catch (Exception exception)
            {
                WriteReport(new[] { "RESULT: FAIL", exception.ToString() });
                Debug.LogException(exception);
                throw;
            }
        }

        [MenuItem("Tools/Wasteland Wardrobe/脚本流程/3 创建换装测试场景")]
        public static void CreateWardrobeScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before creating the wardrobe test scene.");
            EnsureFolder(SceneFolder);
            var characterPrefab = LoadRequired<GameObject>(OutputPrefabPath);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            scene.name = "换装测试场景";
            try
            {
                EditorSceneManager.SetActiveScene(scene);
                for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
                {
                    Scene loaded = SceneManager.GetSceneAt(i);
                    if (loaded.handle != scene.handle && loaded.path == ScenePath)
                        EditorSceneManager.CloseScene(loaded, true);
                }
                var sceneRoot = new GameObject("换装测试场景根节点");
                SceneManager.MoveGameObjectToScene(sceneRoot, scene);

                var spawn = new GameObject("角色展示位");
                spawn.transform.SetParent(sceneRoot.transform, false);
                var character = PrefabUtility.InstantiatePrefab(characterPrefab, scene) as GameObject;
                if (character == null) throw new InvalidOperationException("Could not instantiate the generated character.");
                character.name = "当前换装角色";
                character.transform.SetParent(spawn.transform, false);

                Transform hips = character.GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(x => WardrobeController.NormalizeBoneName(x.name) == "hips");
                if (hips == null) throw new InvalidOperationException("The generated character has no Mixamo Hips.");
                var equipment = new GameObject("Equipment");
                equipment.transform.SetParent(character.transform, false);
                var controller = character.GetComponent<WardrobeController>() ?? character.AddComponent<WardrobeController>();
                controller.Configure(hips, equipment.transform);

                Bounds bounds = ChimeraBuildEngine.CalculateRenderBounds(character);
                float height = Mathf.Max(1f, bounds.size.y);

                var cameraObject = new GameObject("正面预览相机");
                cameraObject.transform.SetParent(sceneRoot.transform, false);
                var camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.035f, .035f, .035f, 1f);
                camera.fieldOfView = 28f;
                Vector3 front = ChimeraBuildEngine.DetectFront(characterPrefab).normalized;
                cameraObject.transform.position = bounds.center + front * (height * 2.35f);
                cameraObject.transform.rotation = Quaternion.LookRotation(bounds.center - cameraObject.transform.position, Vector3.up);
                camera.nearClipPlane = .03f;
                camera.farClipPlane = 100f;
                camera.tag = "MainCamera";

                var keyLightObject = new GameObject("主光");
                keyLightObject.transform.SetParent(sceneRoot.transform, false);
                keyLightObject.transform.rotation = Quaternion.Euler(35f, -35f, 0f);
                var keyLight = keyLightObject.AddComponent<Light>();
                keyLight.type = LightType.Directional;
                keyLight.intensity = 1.15f;
                keyLight.shadows = LightShadows.Soft;

                var fillLightObject = new GameObject("补光");
                fillLightObject.transform.SetParent(sceneRoot.transform, false);
                fillLightObject.transform.position = bounds.center - front * height + Vector3.up * height * .25f;
                var fillLight = fillLightObject.AddComponent<Light>();
                fillLight.type = LightType.Point;
                fillLight.range = height * 4f;
                fillLight.intensity = 1.4f;

                var stage = GameObject.CreatePrimitive(PrimitiveType.Plane);
                stage.name = "预览地面";
                SceneManager.MoveGameObjectToScene(stage, scene);
                stage.transform.SetParent(sceneRoot.transform, true);
                stage.transform.position = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                stage.transform.localScale = Vector3.one * Mathf.Max(1f, height * .35f);

                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                    throw new IOException("Unity failed to save wardrobe scene: " + ScenePath);
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
                Debug.Log("Wardrobe test scene created: " + ScenePath);
            }
            finally
            {
                // Keep the generated wardrobe scene open when it is the only loaded scene.
                if (scene.IsValid() && scene.isLoaded && SceneManager.sceneCount > 1)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        // Optional command-line entry which closes a batch-mode Unity process with a useful exit code.
        public static void RunAllAndExit()
        {
            try { RunAll(); EditorApplication.Exit(0); }
            catch { EditorApplication.Exit(1); }
        }

        static void PrepareSet(string fbxPath, string setName, ICollection<string> records)
        {
            var source = LoadRequired<GameObject>(fbxPath);
            var parts = ChimeraBuildEngine.CollectParts(source);
            foreach (var part in new[] { CharacterPart.Head, CharacterPart.UpperBody, CharacterPart.LowerBody })
            {
                var selected = Pick(parts, part);
                var instance = PrefabUtility.InstantiatePrefab(source) as GameObject;
                if (instance == null) throw new InvalidOperationException("Could not instantiate " + fbxPath);
                try
                {
                    instance.name = setName + PartSuffix(part);
                    int kept = 0;
                    foreach (var renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        string path = ChimeraBuildEngine.RelativeRendererPath(instance.transform, renderer.transform);
                        if (path == selected.rendererPath)
                        {
                            renderer.enabled = true; kept++;
                            var meshCopy = MakeRuntimeReadable(renderer.sharedMesh, instance.name + "_RuntimeMesh");
                            var uv2 = new List<Vector2>(); meshCopy.GetUVs(1, uv2);
                            if (uv2.Count != meshCopy.vertexCount)
                                throw new InvalidOperationException(instance.name + " runtime mesh lost UV2 seam IDs.");
                            string meshPath = PreparedFolder + "/" + instance.name + "_RuntimeMesh.asset";
                            AssetDatabase.CreateAsset(meshCopy, meshPath);
                            renderer.sharedMesh = meshCopy;
                        }
                        else UnityEngine.Object.DestroyImmediate(renderer);
                    }
                    if (kept != 1) throw new InvalidOperationException(instance.name + " expected one renderer, got " + kept);
                    string prefabPath = PreparedFolder + "/" + instance.name + ".prefab";
                    PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
                    var saved = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                    var savedRenderer = saved.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(x => x.enabled && x.sharedMesh != null);
                    var savedUv2 = new List<Vector2>(); savedRenderer.sharedMesh.GetUVs(1, savedUv2);
                    if (savedUv2.Count != savedRenderer.sharedMesh.vertexCount)
                        throw new InvalidOperationException($"{instance.name} saved runtime mesh lost UV2: {savedUv2.Count}/{savedRenderer.sharedMesh.vertexCount}");
                    records.Add(prefabPath);
                }
                finally { UnityEngine.Object.DestroyImmediate(instance); }
            }
        }

        static ChimeraPartSelection Pick(IEnumerable<ChimeraPartSelection> parts, CharacterPart part) =>
            parts.FirstOrDefault(x => x.part == part) ??
            throw new InvalidOperationException("Missing renderer for part " + part);

        static Mesh MakeRuntimeReadable(Mesh source, string name)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var mesh = new Mesh
            {
                name = name,
                indexFormat = source.indexFormat,
                vertices = source.vertices,
                normals = source.normals,
                tangents = source.tangents,
                colors = source.colors,
                boneWeights = source.boneWeights,
                bindposes = source.bindposes,
                subMeshCount = source.subMeshCount
            };
            for (int channel = 0; channel < 8; channel++)
            {
                var values = new List<Vector4>();
                source.GetUVs(channel, values);
                if (values.Count == source.vertexCount) mesh.SetUVs(channel, values);
            }
            for (int sub = 0; sub < source.subMeshCount; sub++)
                mesh.SetIndices(source.GetIndices(sub), source.GetTopology(sub), sub, false, checked((int)source.GetBaseVertex(sub)));
            for (int shape = 0; shape < source.blendShapeCount; shape++)
                for (int frame = 0; frame < source.GetBlendShapeFrameCount(shape); frame++)
                {
                    var dv = new Vector3[source.vertexCount]; var dn = new Vector3[source.vertexCount]; var dt = new Vector3[source.vertexCount];
                    source.GetBlendShapeFrameVertices(shape, frame, dv, dn, dt);
                    mesh.AddBlendShapeFrame(source.GetBlendShapeName(shape), source.GetBlendShapeFrameWeight(shape, frame), dv, dn, dt);
                }
            mesh.bounds = source.bounds;
            mesh.UploadMeshData(false);
            if (!mesh.isReadable) throw new InvalidOperationException(name + " could not be made runtime-readable.");
            return mesh;
        }

        static string PartSuffix(CharacterPart part)
        {
            switch (part)
            {
                case CharacterPart.Head: return "上";
                case CharacterPart.UpperBody: return "中";
                case CharacterPart.LowerBody: return "下";
                default: throw new ArgumentOutOfRangeException(nameof(part));
            }
        }

        static T LoadRequired<T>(string path) where T : UnityEngine.Object
        {
            var value = AssetDatabase.LoadAssetAtPath<T>(path);
            if (value == null) throw new FileNotFoundException("Unity asset not found", path);
            return value;
        }

        static void EnsureHumanoid(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) throw new InvalidOperationException("ModelImporter missing: " + path);
            bool dirty = false;
            if (Mathf.Abs(importer.globalScale - StandardImportScale) > 1e-6f)
            {
                importer.globalScale = StandardImportScale;
                dirty = true;
            }
            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                dirty = true;
            }
            if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                dirty = true;
            }
            if (dirty) importer.SaveAndReimport();
        }

        static void EnsureCleanFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            EnsureFolder(folder);
        }

        static void EnsureFolder(string folder)
        {
            string[] pieces = folder.Split('/');
            string current = pieces[0];
            for (int i = 1; i < pieces.Length; i++)
            {
                string next = current + "/" + pieces[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, pieces[i]);
                current = next;
            }
        }

        static void WriteReport(IEnumerable<string> lines)
        {
            EnsureFolder("Assets/h换装系统/脚本流程");
            string absolute = Path.Combine(Directory.GetCurrentDirectory(), ReportPath);
            File.WriteAllLines(absolute, lines);
            AssetDatabase.ImportAsset(ReportPath, ImportAssetOptions.ForceUpdate);
        }
    }
}
#endif
