using System;
using System.Linq;
using DDDDD.Wardrobe;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DDDDD.Wardrobe.Editor
{
    /// <summary>
    /// Exports fixed male/female 11111 prefabs for animation testing.
    /// The results keep one skeleton, one combined skinned mesh, Avatar,
    /// Animator and materials, but contain no wardrobe runtime components.
    /// </summary>
    public static class DDDDDRiggedCharacterExporter
    {
        const string ScenePath = "Assets/DDDDD/Scenes/DDDDD_七组件五槽位换装测试.unity";
        const string OutputRoot = "Assets/DDDDD/AnimationTestCharacters";

        [MenuItem("Tools/DDDDD/Export Male And Female Rigged Test Characters")]
        public static void ExportFromMenu()
        {
            ExportAll();
            EditorUtility.DisplayDialog(
                "DDDDD Animation Test Characters",
                "Male and female 11111 rigged prefabs were exported to:\n" + OutputRoot,
                "OK");
        }

        public static void ExportForBatch()
        {
            try
            {
                ExportAll();
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(2);
            }
        }

        public static void ExportAll()
        {
            Scene loaded = SceneManager.GetSceneByPath(ScenePath);
            bool openedHere = !loaded.IsValid() || !loaded.isLoaded;
            Scene scene = openedHere
                ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive)
                : loaded;

            try
            {
                DDDDDSevenPartWardrobeProcessor processor = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<DDDDDSevenPartWardrobeProcessor>(true))
                    .FirstOrDefault();
                if (processor == null)
                    throw new InvalidOperationException("The DDDDD test scene has no wardrobe processor.");

                ExportGender(processor, DDDDDCharacterGender.Male, "Male");
                ExportGender(processor, DDDDDCharacterGender.Female, "Female");
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            finally
            {
                if (openedHere && scene.IsValid() && scene.isLoaded)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        static void ExportGender(
            DDDDDSevenPartWardrobeProcessor processor,
            DDDDDCharacterGender gender,
            string folderName)
        {
            if (!processor.TrySelectGender(gender, out string reason))
                throw new InvalidOperationException(gender + " profile cannot be exported: " + reason);

            const string combination = "11111";
            DDDDDSevenPartParts parts = processor.Resolve(combination);
            parts.adjustmentRules = processor.ResolveAdjustmentRules(combination, false);
            parts.seamRules = processor.ResolveSeamRules(combination, false);

            RuntimeAnimatorController controller = gender == DDDDDCharacterGender.Female
                ? processor.FemaleProfile.animatorController
                : processor.MaleAnimatorController;
            GameObject root = DDDDDSevenPartAssembler.Build(
                processor.SubjectSkeletonPrefab,
                parts,
                controller,
                combination,
                out DDDDDSevenPartBuildReport report);

            try
            {
                string folder = OutputRoot + "/" + folderName;
                EnsureAssetFolder(folder);
                string assetStem = gender == DDDDDCharacterGender.Male
                    ? "DDDDD_Male_11111_Rigged"
                    : "DDDDD_Female_11111_Rigged";
                string meshPath = folder + "/" + assetStem + "_Mesh.asset";
                string prefabPath = folder + "/" + assetStem + ".prefab";

                SkinnedMeshRenderer combined = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .FirstOrDefault(renderer =>
                        renderer.name == "FiveSlotCombinedCharacterMesh" && renderer.sharedMesh != null);
                if (combined == null)
                    throw new InvalidOperationException(gender + " build has no combined skinned mesh.");

                foreach (SkinnedMeshRenderer renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (renderer != combined)
                        UnityEngine.Object.DestroyImmediate(renderer);
                }

                foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                    UnityEngine.Object.DestroyImmediate(behaviour);
                foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
                    UnityEngine.Object.DestroyImmediate(collider);

                if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(meshPath) != null)
                    AssetDatabase.DeleteAsset(meshPath);
                Mesh persistentMesh = UnityEngine.Object.Instantiate(combined.sharedMesh);
                persistentMesh.name = assetStem + "_Mesh";
                AssetDatabase.CreateAsset(persistentMesh, meshPath);
                combined.sharedMesh = persistentMesh;

                root.name = assetStem;
                root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                root.transform.localScale = Vector3.one;
                root.SetActive(true);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool success);
                if (!success)
                    throw new InvalidOperationException("Prefab save failed: " + prefabPath);

                ValidateSavedPrefab(prefabPath, gender);
                Debug.Log(
                    $"DDDDD_RIGGED_EXPORT_PASS gender={gender} prefab={prefabPath} " +
                    $"vertices={report.vertexCount} bones={report.boneCount} " +
                    $"bindposes={report.bindPoseCount}");
            }
            finally
            {
                if (root != null)
                    UnityEngine.Object.DestroyImmediate(root);
            }
        }

        static void ValidateSavedPrefab(string path, DDDDDCharacterGender gender)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                throw new InvalidOperationException("Cannot reload prefab: " + path);

            Animator animator = prefab.GetComponentInChildren<Animator>(true);
            SkinnedMeshRenderer[] renderers = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (animator == null || animator.avatar == null || !animator.avatar.isValid)
                throw new InvalidOperationException(gender + " prefab has no valid Animator/Avatar.");
            if (animator.runtimeAnimatorController == null)
                throw new InvalidOperationException(gender + " prefab has no Animator Controller.");
            if (renderers.Length != 1 || renderers[0].sharedMesh == null)
                throw new InvalidOperationException(gender + " prefab must contain one combined skinned mesh.");

            Mesh mesh = renderers[0].sharedMesh;
            if (renderers[0].bones.Length != 65 || mesh.bindposes.Length != 65)
            {
                throw new InvalidOperationException(
                    $"{gender} bones/bindposes={renderers[0].bones.Length}/{mesh.bindposes.Length}; expected 65/65.");
            }
            if (renderers[0].bones.Any(bone => bone == null))
                throw new InvalidOperationException(gender + " prefab has null bone references.");

            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (instance == null)
                throw new InvalidOperationException(gender + " prefab cannot be instantiated.");

            try
            {
                Animator instanceAnimator = instance.GetComponentInChildren<Animator>(true);
                SkinnedMeshRenderer instanceRenderer = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (instanceRenderer.rootBone == null ||
                    !instanceRenderer.rootBone.IsChildOf(instance.transform) ||
                    instanceRenderer.bones.Any(bone => !bone.IsChildOf(instance.transform)))
                {
                    throw new InvalidOperationException(gender + " prefab contains external bone references.");
                }

                instance.SetActive(true);
                instanceAnimator.Rebind();
                instanceAnimator.Update(0f);
                Mesh baked = new Mesh();
                try
                {
                    instanceRenderer.BakeMesh(baked);
                    Bounds bounds = baked.bounds;
                    if (baked.vertexCount != mesh.vertexCount || !IsFinite(bounds.center) ||
                        !IsFinite(bounds.size) || bounds.size.sqrMagnitude < 0.01f)
                    {
                        throw new InvalidOperationException(gender + " baked skinned mesh is invalid or collapsed.");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(baked);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        static void EnsureAssetFolder(string path)
        {
            string current = "Assets";
            foreach (string name in path.Split('/').Skip(1))
            {
                string next = current + "/" + name;
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, name);
                current = next;
            }
        }
    }
}
