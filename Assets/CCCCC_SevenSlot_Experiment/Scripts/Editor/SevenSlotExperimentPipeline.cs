#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Wasteland.Wardrobe.FiveSlot;
using Wasteland.Wardrobe.SevenSlotExperiment;

namespace Wasteland.Wardrobe.SevenSlotExperiment.Editor
{
    public static class SevenSlotExperimentPipeline
    {
        // v3 regression also rebuilds a clean wardrobe-only subject before runtime apply tests.
        const string Root = "Assets/CCCCC_SevenSlot_Experiment";
        const string SourceRoot = Root + "/SourceModels";
        const string PartsRoot = Root + "/Parts";
        const string DataRoot = Root + "/Data";
        const string ValidationRoot = Root + "/Validation";
        const string SceneRoot = Root + "/Scenes";
        const string CatalogPath = DataRoot + "/七部件实验搭配.asset";
        const string ScenePath = SceneRoot + "/七物理部件换装实验.unity";
        const string VisibleApplyScenePath = SceneRoot + "/七组件真实换装循环测试.unity";
        const string Marker = Root + "/PrepareAndTest.once";
        const string SubjectPath = "Assets/CCCCC/BONE/Human.prefab";
        const string CleanSubjectPath = DataRoot + "/Human_换装专用干净骨架.prefab";

        static readonly (string slot, string label)[] Slots =
        {
            ("H", "头部"), ("T", "上衣"), ("GL", "左手套"), ("GR", "右手套"),
            ("P", "裤子"), ("SL", "左鞋"), ("SR", "右鞋"),
        };

        [InitializeOnLoadMethod]
        static void Schedule()
        {
            // Use the editor update loop instead of delayCall. Another project editor callback
            // currently throws while creating its quality profile, which can abort later delay calls.
            EditorApplication.update -= PollMarker;
            EditorApplication.update += PollMarker;
        }

        static void PollMarker()
        {
            if (!File.Exists(Absolute(Marker)))
            {
                // Keep the lightweight watcher alive. Validation markers are commonly created
                // after the editor has already finished its domain reload; unsubscribing here
                // made later PrepareAndTest.once files silently do nothing until another compile.
                return;
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
                return;
            }
            EditorApplication.update -= PollMarker;
            TryRun();
        }

        public static void RunBatch()
        {
            string marker = Absolute(Marker);
            if (!File.Exists(marker)) File.WriteAllText(marker, "batch");
            TryRun();
            string problem = Absolute(ValidationRoot + "/七部件实验问题_自动生成.txt");
            if (File.Exists(problem))
                throw new InvalidOperationException(File.ReadAllText(problem));
        }

        static void TryRun()
        {
            string marker = Absolute(Marker);
            if (!File.Exists(marker)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                Schedule();
                return;
            }
            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
                Schedule();
                return;
            }
            // Delete through Unity first so the marker's generated .meta file is removed as well.
            // The filesystem fallback covers the first batch run before AssetDatabase imported it.
            if (!AssetDatabase.DeleteAsset(Marker))
            {
                File.Delete(marker);
                string markerMeta = marker + ".meta";
                if (File.Exists(markerMeta)) File.Delete(markerMeta);
            }
            AssetDatabase.Refresh();
            string problem = Absolute(ValidationRoot + "/七部件实验问题_自动生成.txt");
            try
            {
                EnsureFolder(PartsRoot);
                EnsureFolder(DataRoot);
                EnsureFolder(ValidationRoot);
                EnsureFolder(SceneRoot);
                Material humanMaterial = MaterialFromPrefab("Assets/CCCCC/Parts/人/Prefabs/人上.prefab");
                Material veteranMaterial = MaterialFromPrefab("Assets/CCCCC/Parts/久经沙场/Prefabs/久经沙场中.prefab");
                foreach (string character in new[] { "人", "久经沙场" })
                {
                    EnsureFolder(PartsRoot + "/" + character);
                    foreach (var slot in Slots)
                    {
                        string source = $"{SourceRoot}/{character}_{slot.slot}_{slot.label}.fbx";
                        ConfigureImporter(source);
                        CreatePartPrefab(source, $"{PartsRoot}/{character}/{character}_{slot.slot}_{slot.label}.prefab",
                            character == "人" ? humanMaterial : veteranMaterial);
                    }
                }

                var catalog = AssetDatabase.LoadAssetAtPath<FiveSlotCatalog>(CatalogPath);
                if (catalog == null)
                {
                    catalog = ScriptableObject.CreateInstance<FiveSlotCatalog>();
                    AssetDatabase.CreateAsset(catalog, CatalogPath);
                }
                catalog.subjectSkeletonPrefab = CreateCleanSubjectPrefab(Load<GameObject>(SubjectPath));
                catalog.outfit1 = MakeSet("11111 第一套（七物理部件）", "人");
                catalog.outfit2 = MakeSet("22222 第二套（七物理部件）", "久经沙场");
                EditorUtility.SetDirty(catalog);
                AssetDatabase.SaveAssets();

                Validate(catalog);
                ValidatePositionTracking(catalog);
                CreateScene(catalog);
                CreateVisibleApplyScene(catalog);
                if (File.Exists(problem)) File.Delete(problem);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("SEVEN_SLOT_EXPERIMENT_PASS");
            }
            catch (Exception exception)
            {
                EnsureFolder(ValidationRoot);
                File.WriteAllText(problem, exception.ToString());
                AssetDatabase.Refresh();
                Debug.LogException(exception);
            }
        }

        static GameObject CreateCleanSubjectPrefab(GameObject source)
        {
            GameObject instance = PrefabUtility.InstantiatePrefab(source) as GameObject;
            if (instance == null) throw new InvalidOperationException("无法实例化原始 Human 主体骨架。");
            int removedMissing = 0;
            int removedRuntimeControllers = 0;
            try
            {
                instance.name = "Human_换装专用干净骨架";
                foreach (Transform value in instance.GetComponentsInChildren<Transform>(true))
                    removedMissing += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(value.gameObject);

                // Strip gameplay behaviours in dependency order. SimpleActionAnimator requires
                // SimpleWASDController, which in turn requires CharacterController; deleting the
                // controller first leaves all three on the supposedly clean wardrobe skeleton.
                foreach (SimpleActionAnimator value in instance.GetComponentsInChildren<SimpleActionAnimator>(true))
                {
                    UnityEngine.Object.DestroyImmediate(value);
                    removedRuntimeControllers++;
                }
                foreach (MonoBehaviour value in instance.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (value == null || value is SimpleActionAnimator || value is SimpleWASDController ||
                        value is TopDownCameraFollow) continue;
                    UnityEngine.Object.DestroyImmediate(value);
                    removedRuntimeControllers++;
                }
                foreach (TopDownCameraFollow value in instance.GetComponentsInChildren<TopDownCameraFollow>(true))
                {
                    UnityEngine.Object.DestroyImmediate(value);
                    removedRuntimeControllers++;
                }
                foreach (SimpleWASDController value in instance.GetComponentsInChildren<SimpleWASDController>(true))
                {
                    UnityEngine.Object.DestroyImmediate(value);
                    removedRuntimeControllers++;
                }
                foreach (CharacterController value in instance.GetComponentsInChildren<CharacterController>(true))
                {
                    UnityEngine.Object.DestroyImmediate(value);
                    removedRuntimeControllers++;
                }

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(instance, CleanSubjectPath);
                if (saved == null) throw new InvalidOperationException("保存换装专用干净骨架 Prefab 失败。");
                Debug.Log($"WARDROBE_CLEAN_SUBJECT_READY missingScriptsRemoved={removedMissing} " +
                          $"runtimeControllersRemoved={removedRuntimeControllers} path={CleanSubjectPath}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
            AssetDatabase.ImportAsset(CleanSubjectPath, ImportAssetOptions.ForceUpdate);
            return Load<GameObject>(CleanSubjectPath);
        }

        static void ConfigureImporter(string path)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(path) as ModelImporter
                ?? throw new InvalidOperationException("不是 FBX：" + path);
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
            GameObject instance = PrefabUtility.InstantiatePrefab(Load<GameObject>(sourcePath)) as GameObject;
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
                renderers[0].sharedMaterials = Enumerable.Repeat(material,
                    Mathf.Max(1, renderers[0].sharedMesh.subMeshCount)).ToArray();
                PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        static FiveSlotOutfitSet MakeSet(string displayName, string character) => new FiveSlotOutfitSet
        {
            displayName = displayName,
            parts = new FiveSlotParts
            {
                alreadyCanonicalHumanRig = true,
                trackLimbPosition = true,
                head = Part(character, "H", "头部"),
                top = Part(character, "T", "上衣"),
                gloveLeft = Part(character, "GL", "左手套"),
                gloveRight = Part(character, "GR", "右手套"),
                pants = Part(character, "P", "裤子"),
                shoeLeft = Part(character, "SL", "左鞋"),
                shoeRight = Part(character, "SR", "右鞋"),
            },
        };

        static FiveSlotParts Resolve(FiveSlotCatalog catalog, string code) => new FiveSlotParts
        {
            alreadyCanonicalHumanRig = true,
            trackLimbPosition = true,
            head = code[0] == '1' ? catalog.outfit1.parts.head : catalog.outfit2.parts.head,
            top = code[1] == '1' ? catalog.outfit1.parts.top : catalog.outfit2.parts.top,
            gloveLeft = code[2] == '1' ? catalog.outfit1.parts.gloveLeft : catalog.outfit2.parts.gloveLeft,
            gloveRight = code[2] == '1' ? catalog.outfit1.parts.gloveRight : catalog.outfit2.parts.gloveRight,
            pants = code[3] == '1' ? catalog.outfit1.parts.pants : catalog.outfit2.parts.pants,
            shoeLeft = code[4] == '1' ? catalog.outfit1.parts.shoeLeft : catalog.outfit2.parts.shoeLeft,
            shoeRight = code[4] == '1' ? catalog.outfit1.parts.shoeRight : catalog.outfit2.parts.shoeRight,
        };

        static void Validate(FiveSlotCatalog catalog)
        {
            var clips = new[] { "Run Forward.fbx", "Jumping.fbx" }.Select(LoadClip).ToArray();
            bool canRender = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            var appearanceFingerprints = new Dictionary<string, string>();
            var renderFingerprints = new Dictionary<string, string>();
            var lines = new List<string>
            {
                "# 七物理部件 Unity 实验报告", "",
                "- 内部部件：H/T/GL/GR/P/SL/SR",
                "- 逻辑界面：头部/上衣/手套/裤子/鞋子",
                "- 外观指纹直接来自最终合并网格、三角面和材质；四个组合必须互不相同。",
                canRender
                    ? "- 当前使用真实图形设备，额外要求四张角色截图像素指纹互不相同。"
                    : "- 当前为 -nographics，明确跳过截图，不再把纯灰空图误判为通过。", "",
                "| 组合 | 静态接缝(m) | 动态接缝(m) | 静止位适配(m) | 手脚位置追踪(m) | 初始接缝校正(m) | 平滑最大位移(m) | 骨骼/BindPose | 外观指纹 | 渲染指纹 |",
                "|---|---:|---:|---:|---:|---:|---:|---:|---|---|",
            };
            foreach (string code in new[] { "11111", "22222", "12121", "21212" })
            {
                GameObject result = FiveSlotRuntimeAssembler.Build(catalog.subjectSkeletonPrefab,
                    Resolve(catalog, code), null, code, out FiveSlotBuildReport report);
                try
                {
                    result.SetActive(true);
                    var renderer = result.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .Single(value => value.enabled && value.sharedMesh != null);
                    float staticError = MeasureBakedSeams(renderer);
                    float dynamicError = 0f;
                    foreach (AnimationClip clip in clips)
                        for (int frame = 0; frame <= 20; frame++)
                        {
                            clip.SampleAnimation(result, clip.length * frame / 20f);
                            dynamicError = Mathf.Max(dynamicError, MeasureBakedSeams(renderer));
                        }
                    if (staticError > 1e-5f || dynamicError > 1e-4f)
                        throw new InvalidOperationException($"{code} 接缝失败：static={staticError}, dynamic={dynamicError}");
                    if (report.maximumRestPoseCorrection > 0.005f)
                        throw new InvalidOperationException($"{code} 已使用 HumanCanonical FBX，但仍发生过大静止位二次适配：{report.maximumRestPoseCorrection:F7}m");
                    if (report.maximumSeamSmoothingDisplacement > 0.01f)
                        throw new InvalidOperationException($"{code} 接缝平滑位移过大：{report.maximumSeamSmoothingDisplacement:F7}m");
                    string appearanceFingerprint = AppearanceFingerprint(renderer);
                    appearanceFingerprints[code] = appearanceFingerprint;
                    clips[0].SampleAnimation(result, clips[0].length * 0.42f);
                    string renderFingerprint = "SKIPPED_NO_GRAPHICS";
                    if (canRender)
                    {
                        renderFingerprint = Capture(result, renderer,
                            ValidationRoot + $"/{code}_Run_Unity.png");
                        renderFingerprints[code] = renderFingerprint;
                        CaptureBoneCloseup(result, renderer, "lefthand", ValidationRoot + $"/{code}_LeftWrist_Closeup.png");
                        CaptureBoneCloseup(result, renderer, "righthand", ValidationRoot + $"/{code}_RightWrist_Closeup.png");
                        CaptureBoneCloseup(result, renderer, "leftfoot", ValidationRoot + $"/{code}_LeftAnkle_Closeup.png");
                        CaptureBoneCloseup(result, renderer, "rightfoot", ValidationRoot + $"/{code}_RightAnkle_Closeup.png");
                    }
                    else DeleteVisualOutputs(code);
                    lines.Add($"| {code} | {staticError:F8} | {dynamicError:F8} | {report.maximumRestPoseCorrection:F8} | " +
                              $"{report.maximumLimbTrackingCorrection:F8} | " +
                              $"{report.maximumSeamError:F8} | {report.maximumSeamSmoothingDisplacement:F8} | " +
                              $"{renderer.bones.Length}/{renderer.sharedMesh.bindposes.Length} | " +
                              $"`{appearanceFingerprint}` | `{renderFingerprint}` |");
                }
                finally { UnityEngine.Object.DestroyImmediate(result); }
            }
            if (appearanceFingerprints.Values.Distinct().Count() != appearanceFingerprints.Count)
                throw new InvalidOperationException("真实换装失败：四个组合产生了重复的最终网格/材质外观指纹。" +
                    string.Join("; ", appearanceFingerprints.Select(value => value.Key + "=" + value.Value)));
            if (canRender && renderFingerprints.Values.Distinct().Count() != renderFingerprints.Count)
                throw new InvalidOperationException("真实换装截图失败：四个组合的渲染像素没有全部发生变化。" +
                    string.Join("; ", renderFingerprints.Select(value => value.Key + "=" + value.Value)));
            lines.Add("");
            lines.Add("- 外观唯一性：PASS（4/4）。");
            lines.Add(canRender ? "- 可见渲染唯一性：PASS（4/4）。" : "- 可见渲染唯一性：SKIPPED_NO_GRAPHICS。");
            File.WriteAllLines(Absolute(ValidationRoot + "/七物理部件Unity实验报告.md"), lines);
        }

        static void ValidatePositionTracking(FiveSlotCatalog catalog)
        {
            FiveSlotParts baselineParts = Resolve(catalog, "12121");
            baselineParts.trackLimbPosition = true;
            var temporary = new List<(GameObject root, Mesh mesh)>();
            FiveSlotParts shiftedParts = Resolve(catalog, "12121");
            // Imported FBX mesh-local coordinates are centimetres behind a 0.01 renderer matrix.
            // These values therefore produce approximately 2–3cm offsets in Unity world space.
            shiftedParts.gloveLeft = ShiftedPart(shiftedParts.gloveLeft,
                new Vector3(2.5f, 1.2f, -0.8f), Quaternion.Euler(7f, -9f, 5f), temporary);
            shiftedParts.gloveRight = ShiftedPart(shiftedParts.gloveRight,
                new Vector3(-1.8f, 1.0f, 0.7f), Quaternion.Euler(-6f, 8f, -4f), temporary);
            shiftedParts.shoeLeft = ShiftedPart(shiftedParts.shoeLeft,
                new Vector3(1.2f, 1.8f, 0.5f), Quaternion.identity, temporary);
            shiftedParts.shoeRight = ShiftedPart(shiftedParts.shoeRight,
                new Vector3(-1.4f, 1.6f, -0.6f), Quaternion.identity, temporary);
            GameObject baseline = null;
            GameObject tracked = null;
            GameObject untracked = null;
            try
            {
                baseline = FiveSlotRuntimeAssembler.Build(catalog.subjectSkeletonPrefab, baselineParts,
                    null, "12121_baseline", out _);
                shiftedParts.trackLimbPosition = true;
                tracked = FiveSlotRuntimeAssembler.Build(catalog.subjectSkeletonPrefab, shiftedParts,
                    null, "12121_shifted_tracked", out FiveSlotBuildReport trackedReport);
                shiftedParts.trackLimbPosition = false;
                untracked = FiveSlotRuntimeAssembler.Build(catalog.subjectSkeletonPrefab, shiftedParts,
                    null, "12121_shifted_untracked", out FiveSlotBuildReport untrackedReport);

                Vector3[] baselineVertices = Combined(baseline).sharedMesh.vertices;
                Vector3[] trackedVertices = Combined(tracked).sharedMesh.vertices;
                Vector3[] untrackedVertices = Combined(untracked).sharedMesh.vertices;
                if (baselineVertices.Length != trackedVertices.Length || baselineVertices.Length != untrackedVertices.Length)
                    throw new InvalidOperationException("位置追踪压力测试的组合顶点数不一致。");
                float trackedDifference = 0f;
                float untrackedDifference = 0f;
                for (int index = 0; index < baselineVertices.Length; index++)
                {
                    trackedDifference = Mathf.Max(trackedDifference,
                        Vector3.Distance(baselineVertices[index], trackedVertices[index]));
                    untrackedDifference = Mathf.Max(untrackedDifference,
                        Vector3.Distance(baselineVertices[index], untrackedVertices[index]));
                }
                Debug.Log($"POSITION_TRACKING_STRESS trackedCorrection={trackedReport.maximumLimbTrackingCorrection:F8} " +
                          $"trackedSeam={trackedReport.maximumSeamError:F8} untrackedSeam={untrackedReport.maximumSeamError:F8} " +
                          $"trackedDifference={trackedDifference:F8} untrackedDifference={untrackedDifference:F8}");
                if (trackedDifference > 1e-4f)
                    throw new InvalidOperationException($"七组件位置追踪未恢复偏移部件：{trackedDifference:F7}m。");
                if (trackedReport.maximumLimbTrackingCorrection < 0.005f)
                    throw new InvalidOperationException($"位置追踪开启后没有记录到有效校正量：" +
                        $"tracking={trackedReport.maximumLimbTrackingCorrection:F8}, " +
                        $"trackedSeam={trackedReport.maximumSeamError:F8}, untrackedSeam={untrackedReport.maximumSeamError:F8}。");
                if (trackedReport.maximumSeamError > 1e-4f)
                    throw new InvalidOperationException($"位置追踪后的焊接前接口误差仍过大：{trackedReport.maximumSeamError:F7}m。");
                if (untrackedReport.maximumSeamError < 0.005f)
                    throw new InvalidOperationException("关闭位置追踪后未观察到注入的接口偏移，压力测试无效。");
                File.WriteAllLines(Absolute(ValidationRoot + "/七组件手脚位置追踪压力测试.md"), new[]
                {
                    "# 七组件手脚位置追踪压力测试", "",
                    "- 测试组合：12121",
                    "- 对 GL/GR 分别注入 2～3cm 位移和独立三轴旋转，对 SL/SR 注入独立位置偏移。",
                    "- 手腕追踪：ForeArm→Hand 骨骼轴 + PCA 扭转 + 固定80%内点的 Horn/Kabsch 刚体拟合。",
                    "- 脚踝追踪：Ankle64 接缝坐标架刚性平移与限幅旋转。",
                    $"- 开启追踪后相对基准最大顶点误差：{trackedDifference:F8}m",
                    $"- 关闭追踪后最终相对基准最大顶点误差：{untrackedDifference:F8}m（局部过渡带也会参与修正）",
                    $"- 系统记录的最大整体追踪位移：{trackedReport.maximumLimbTrackingCorrection:F8}m",
                    $"- 开启/关闭追踪的初始接缝误差：{trackedReport.maximumSeamError:F8}/{untrackedReport.maximumSeamError:F8}m",
                    "- 结论：PASS",
                });
            }
            finally
            {
                if (baseline != null) UnityEngine.Object.DestroyImmediate(baseline);
                if (tracked != null) UnityEngine.Object.DestroyImmediate(tracked);
                if (untracked != null) UnityEngine.Object.DestroyImmediate(untracked);
                foreach (var value in temporary)
                {
                    if (value.root != null) UnityEngine.Object.DestroyImmediate(value.root);
                    if (value.mesh != null) UnityEngine.Object.DestroyImmediate(value.mesh);
                }
            }
        }

        static GameObject ShiftedPart(GameObject source, Vector3 localOffset, Quaternion localRotation,
            List<(GameObject root, Mesh mesh)> temporary)
        {
            GameObject clone = UnityEngine.Object.Instantiate(source);
            clone.name = source.name + "_PositionTrackingStress";
            clone.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            clone.transform.localScale = Vector3.one;
            SkinnedMeshRenderer renderer = clone.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Single(value => value.enabled && value.sharedMesh != null);
            Mesh mesh = UnityEngine.Object.Instantiate(renderer.sharedMesh);
            mesh.name = renderer.sharedMesh.name + "_InjectedOffset";
            Vector3[] vertices = mesh.vertices;
            Vector3 pivot = mesh.bounds.center;
            for (int index = 0; index < vertices.Length; index++)
                vertices[index] = pivot + localRotation * (vertices[index] - pivot) + localOffset;
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            renderer.sharedMesh = mesh;
            temporary.Add((clone, mesh));
            return clone;
        }

        static SkinnedMeshRenderer Combined(GameObject root) =>
            root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Single(value => value.enabled && value.sharedMesh != null);

        static float MeasureBakedSeams(SkinnedMeshRenderer renderer)
        {
            var mesh = new Mesh();
            try
            {
                renderer.BakeMesh(mesh, true);
                var uv2 = new List<Vector2>();
                renderer.sharedMesh.GetUVs(1, uv2);
                var values = new Dictionary<(int role, int id), List<Vector3>>();
                Vector3[] vertices = mesh.vertices;
                for (int index = 0; index < uv2.Count; index++)
                {
                    int role = Mathf.RoundToInt(uv2[index].x);
                    int id = Mathf.RoundToInt(uv2[index].y);
                    if (role < 1 || role > 12 || id < 1) continue;
                    if (!values.TryGetValue((role, id), out var points))
                        values[(role, id)] = points = new List<Vector3>();
                    points.Add(renderer.transform.TransformPoint(vertices[index]));
                }
                var pairs = new[] { (1, 2, 24), (3, 4, 72), (5, 6, 40), (7, 8, 40), (9, 10, 64), (11, 12, 64) };
                float maximum = 0f;
                foreach (var pair in pairs)
                    for (int id = 1; id <= pair.Item3; id++)
                    {
                        if (!values.TryGetValue((pair.Item1, id), out var anchors) ||
                            !values.TryGetValue((pair.Item2, id), out var movers))
                            throw new InvalidOperationException($"缺少接缝 Role {pair.Item1}/{pair.Item2} ID {id}");
                        Vector3 target = anchors.Aggregate(Vector3.zero, (sum, point) => sum + point) / anchors.Count;
                        foreach (Vector3 mover in movers) maximum = Mathf.Max(maximum, Vector3.Distance(target, mover));
                    }
                return maximum;
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        static string AppearanceFingerprint(SkinnedMeshRenderer renderer)
        {
            unchecked
            {
                const ulong offset = 1469598103934665603UL;
                const ulong prime = 1099511628211UL;
                ulong hash = offset;
                Mesh mesh = renderer.sharedMesh;
                foreach (Vector3 value in mesh.vertices)
                {
                    hash = (hash ^ (uint)Mathf.RoundToInt(value.x * 100000f)) * prime;
                    hash = (hash ^ (uint)Mathf.RoundToInt(value.y * 100000f)) * prime;
                    hash = (hash ^ (uint)Mathf.RoundToInt(value.z * 100000f)) * prime;
                }
                for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                    foreach (int index in mesh.GetIndices(subMesh))
                        hash = (hash ^ (uint)index) * prime;
                foreach (Material material in renderer.sharedMaterials)
                {
                    string identity = material == null ? "<null>" :
                        AssetDatabase.GetAssetPath(material) + "|" + material.name;
                    foreach (char value in identity) hash = (hash ^ value) * prime;
                }
                return hash.ToString("X16");
            }
        }

        static string PixelFingerprint(Texture2D texture, string output)
        {
            Color32[] pixels = texture.GetPixels32();
            byte minR = 255, minG = 255, minB = 255;
            byte maxR = 0, maxG = 0, maxB = 0;
            unchecked
            {
                const ulong offset = 1469598103934665603UL;
                const ulong prime = 1099511628211UL;
                ulong hash = offset;
                foreach (Color32 pixel in pixels)
                {
                    minR = Math.Min(minR, pixel.r); minG = Math.Min(minG, pixel.g); minB = Math.Min(minB, pixel.b);
                    maxR = Math.Max(maxR, pixel.r); maxG = Math.Max(maxG, pixel.g); maxB = Math.Max(maxB, pixel.b);
                    hash = (hash ^ pixel.r) * prime;
                    hash = (hash ^ pixel.g) * prime;
                    hash = (hash ^ pixel.b) * prime;
                }
                int range = maxR - minR + maxG - minG + maxB - minB;
                if (range < 12)
                    throw new InvalidOperationException($"{output} 是空白/近似纯色截图，颜色范围只有 {range}，不能作为换装验证。" );
                return hash.ToString("X16");
            }
        }

        static void DeleteVisualOutputs(string code)
        {
            foreach (string suffix in new[]
            {
                "Run_Unity", "LeftWrist_Closeup", "RightWrist_Closeup",
                "LeftAnkle_Closeup", "RightAnkle_Closeup",
            })
            {
                string path = ValidationRoot + $"/{code}_{suffix}.png";
                if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) != null || File.Exists(Absolute(path)))
                    AssetDatabase.DeleteAsset(path);
            }
        }

        static string Capture(GameObject result, SkinnedMeshRenderer renderer, string output)
        {
            const int layer = 31;
            foreach (Transform value in result.GetComponentsInChildren<Transform>(true)) value.gameObject.layer = layer;
            Bounds bounds = renderer.bounds;
            var cameraObject = new GameObject("SevenSlotCamera") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
            var lightObject = new GameObject("SevenSlotLight") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
            var renderTexture = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(1024, 1024, TextureFormat.RGB24, false);
            Camera camera = null;
            string fingerprint = null;
            try
            {
                camera = cameraObject.AddComponent<Camera>();
                camera.cullingMask = 1 << layer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.04f, 0.04f, 0.05f, 1f);
                camera.orthographic = true;
                camera.orthographicSize = Mathf.Max(0.5f, bounds.extents.y * 1.12f);
                camera.transform.position = bounds.center + Vector3.forward * 6f;
                camera.transform.LookAt(bounds.center);
                camera.targetTexture = renderTexture;
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.4f;
                light.cullingMask = 1 << layer;
                lightObject.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
                camera.Render();
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0, 0, 1024, 1024), 0, 0);
                texture.Apply();
                RenderTexture.active = previous;
                fingerprint = PixelFingerprint(texture, output);
                File.WriteAllBytes(Absolute(output), texture.EncodeToPNG());
            }
            finally
            {
                if (camera != null) camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(texture);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
            }
            return fingerprint;
        }

        static void CaptureBoneCloseup(GameObject result, SkinnedMeshRenderer renderer,
            string normalizedBoneName, string output)
        {
            Transform focus = renderer.bones.FirstOrDefault(value => value != null &&
                FiveSlotRuntimeAssembler.NormalizeBoneName(value.name) == normalizedBoneName);
            if (focus == null) throw new InvalidOperationException("近景截图缺少骨骼：" + normalizedBoneName);
            const int layer = 31;
            foreach (Transform value in result.GetComponentsInChildren<Transform>(true)) value.gameObject.layer = layer;
            var cameraObject = new GameObject("SevenSlotCloseupCamera") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
            var lightObject = new GameObject("SevenSlotCloseupLight") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
            var renderTexture = new RenderTexture(768, 768, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(768, 768, TextureFormat.RGB24, false);
            Camera camera = null;
            try
            {
                camera = cameraObject.AddComponent<Camera>();
                camera.cullingMask = 1 << layer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.04f, 0.04f, 0.05f, 1f);
                camera.orthographic = true;
                camera.orthographicSize = Mathf.Max(0.09f, renderer.bounds.size.y * 0.14f);
                bool foot = normalizedBoneName.EndsWith("foot", StringComparison.Ordinal);
                Vector3 view = foot
                    ? new Vector3(Mathf.Approximately(focus.position.x, 0f) ? 1f : Mathf.Sign(focus.position.x),
                        0.15f, 0.2f).normalized
                    : Vector3.forward;
                camera.transform.position = focus.position + view * 4f;
                camera.transform.LookAt(focus.position);
                camera.targetTexture = renderTexture;
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.4f;
                light.cullingMask = 1 << layer;
                lightObject.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
                camera.Render();
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0, 0, 768, 768), 0, 0);
                texture.Apply();
                RenderTexture.active = previous;
                File.WriteAllBytes(Absolute(output), texture.EncodeToPNG());
            }
            finally
            {
                if (camera != null) camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(texture);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
            }
        }

        static void CreateVisibleApplyScene(FiveSlotCatalog catalog)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            var systems = new GameObject("真实换装循环测试系统");
            var playerRoot = new GameObject("PlayerRoot");
            var output = new GameObject("CharacterVisual");
            output.transform.SetParent(playerRoot.transform, false);

            GameObject initial = PrefabUtility.InstantiatePrefab(catalog.subjectSkeletonPrefab) as GameObject;
            if (initial == null) throw new InvalidOperationException("真实换装循环测试无法实例化主体 Human。");
            initial.name = "InitialHuman_等待真实换装";
            initial.transform.SetParent(output.transform, false);
            initial.transform.localPosition = Vector3.zero;
            initial.transform.localRotation = Quaternion.identity;
            initial.transform.localScale = Vector3.one;

            var processor = systems.AddComponent<FiveSlotWardrobeProcessor>();
            processor.Configure(catalog.subjectSkeletonPrefab, output.transform, initial,
                catalog.outfit1, catalog.outfit2);
            var visibleTest = systems.AddComponent<SevenSlotWardrobeVisibleApplyTest>();
            visibleTest.Configure(processor, true, 1.5f);

            var capsule = playerRoot.AddComponent<CharacterController>();
            capsule.height = 1.9f;
            capsule.radius = 0.25f;
            capsule.center = new Vector3(0f, 0.95f, 0f);
            playerRoot.AddComponent<SimpleWASDController>();
            EnsureTestGround();

            Camera camera = UnityEngine.Object.FindObjectOfType<Camera>();
            if (camera != null)
            {
                camera.transform.position = new Vector3(0f, 1.4f, 3.8f);
                camera.transform.LookAt(new Vector3(0f, 0.9f, 0f));
                var follow = camera.gameObject.AddComponent<TopDownCameraFollow>();
                follow.SetTarget(playerRoot.transform);
                // Positive Z shows the character's front for the current Human convention.
                follow.SetViewOffset(new Vector3(0f, 1.4f, 3.8f));
            }

            Light light = UnityEngine.Object.FindObjectOfType<Light>();
            if (light != null)
            {
                light.intensity = 1.25f;
                light.transform.rotation = Quaternion.Euler(40f, -35f, 0f);
            }
            EditorSceneManager.SaveScene(scene, VisibleApplyScenePath);
        }

        static void CreateScene(FiveSlotCatalog catalog)
        {
            var existing = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
            if (existing != null)
            {
                var preserved = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var existingProcessor = UnityEngine.Object.FindObjectOfType<FiveSlotWardrobeProcessor>();
                if (existingProcessor == null)
                    throw new InvalidOperationException("现有七部件换装场景缺少 FiveSlotWardrobeProcessor。");
                GameObject previous = existingProcessor.CurrentCharacter;
                Transform existingOutput = previous == null ? null : previous.transform.parent;
                if (existingOutput == null)
                {
                    GameObject outputObject = GameObject.Find("CharacterVisual");
                    existingOutput = outputObject == null ? null : outputObject.transform;
                }
                if (existingOutput == null)
                    throw new InvalidOperationException("现有七部件换装场景缺少 CharacterVisual 输出节点。");

                GameObject replacementInitial = PrefabUtility.InstantiatePrefab(catalog.subjectSkeletonPrefab) as GameObject;
                if (replacementInitial == null)
                    throw new InvalidOperationException("无法为现有七部件换装场景实例化干净主体骨架。");
                replacementInitial.name = "InitialHuman_干净换装骨架";
                replacementInitial.transform.SetParent(existingOutput, false);
                replacementInitial.transform.localPosition = Vector3.zero;
                replacementInitial.transform.localRotation = Quaternion.identity;
                replacementInitial.transform.localScale = Vector3.one;
                existingProcessor.Configure(catalog.subjectSkeletonPrefab, existingOutput, replacementInitial,
                    catalog.outfit1, catalog.outfit2);
                if (previous != null) UnityEngine.Object.DestroyImmediate(previous);

                EnsureTestGround();
                EditorSceneManager.MarkSceneDirty(preserved);
                EditorSceneManager.SaveScene(preserved, ScenePath);
                return;
            }
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var systems = new GameObject("七物理部件换装实验系统");
            var playerRoot = new GameObject("PlayerRoot");
            var output = new GameObject("CharacterVisual");
            output.transform.SetParent(playerRoot.transform, false);
            GameObject initial = PrefabUtility.InstantiatePrefab(catalog.subjectSkeletonPrefab) as GameObject;
            initial.name = "InitialHuman";
            initial.transform.SetParent(output.transform, false);
            initial.transform.localPosition = Vector3.zero;
            initial.transform.localRotation = Quaternion.identity;
            initial.transform.localScale = Vector3.one;
            var previewRoot = new GameObject("SevenSlotPreviewRoot");
            previewRoot.transform.position = new Vector3(2.3f, 0f, 0f);
            var processor = systems.AddComponent<FiveSlotWardrobeProcessor>();
            processor.Configure(catalog.subjectSkeletonPrefab, output.transform, initial, catalog.outfit1, catalog.outfit2);
            var preview = systems.AddComponent<FiveSlotTPosePreview>();
            preview.Configure(processor, previewRoot.transform);
            var ui = systems.AddComponent<FiveSlotWardrobeUI>();
            ui.Configure(processor, preview);
            var capsule = playerRoot.AddComponent<CharacterController>();
            capsule.height = 1.9f;
            capsule.radius = 0.25f;
            capsule.center = new Vector3(0f, 0.95f, 0f);
            playerRoot.AddComponent<SimpleWASDController>();
            EnsureTestGround();
            Camera camera = UnityEngine.Object.FindObjectOfType<Camera>();
            if (camera != null)
            {
                var follow = camera.gameObject.AddComponent<TopDownCameraFollow>();
                follow.SetTarget(playerRoot.transform);
                follow.SetViewOffset(new Vector3(0f, 2f, -3f));
            }
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        static void EnsureTestGround()
        {
            const string groundName = "WardrobeTestGround_禁止删除";
            GameObject ground = GameObject.Find(groundName);
            if (ground == null)
            {
                ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = groundName;
                ground.transform.position = new Vector3(0f, -0.1f, 0f);
                ground.transform.localScale = new Vector3(20f, 0.2f, 20f);
                ground.isStatic = true;
            }
            Collider collider = ground.GetComponent<Collider>();
            if (collider == null) collider = ground.AddComponent<BoxCollider>();
            collider.isTrigger = false;
        }

        static AnimationClip LoadClip(string file) =>
            AssetDatabase.LoadAllAssetsAtPath("Assets/CCCCC/animate/" + file).OfType<AnimationClip>()
                .First(value => !value.name.StartsWith("__preview__", StringComparison.Ordinal));

        static Material MaterialFromPrefab(string path)
        {
            var renderer = Load<GameObject>(path).GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(value => value.sharedMaterial != null);
            return renderer == null ? throw new InvalidOperationException("缺少材质：" + path) : renderer.sharedMaterial;
        }

        static GameObject Part(string character, string slot, string label) =>
            Load<GameObject>($"{PartsRoot}/{character}/{character}_{slot}_{label}.prefab");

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

        static string Absolute(string assetPath) => Path.Combine(Directory.GetCurrentDirectory(),
            assetPath.Replace('/', Path.DirectorySeparatorChar));
    }
}
#endif
