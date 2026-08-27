#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Wasteland.Wardrobe.FiveSlot;

namespace Wasteland.Wardrobe.FiveSlot.Editor
{
    /// <summary>One-shot visual QA for the most seam-heavy cross-outfit combination.</summary>
    public static class FiveSlotVisualCapture
    {
        const string Root = "Assets/CCCCC_FiveSlot";
        const string Marker = Root + "/CaptureVisual.once";

        [InitializeOnLoadMethod]
        static void Schedule() => EditorApplication.delayCall += TryCapture;

        static void TryCapture()
        {
            string marker = Absolute(Marker);
            if (!File.Exists(marker)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryCapture;
                return;
            }
            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
                EditorApplication.delayCall += TryCapture;
                return;
            }
            File.Delete(marker);
            AssetDatabase.Refresh();

            GameObject result = null;
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<FiveSlotCatalog>(Root + "/Data/五槽位标准搭配.asset");
                if (catalog == null) throw new InvalidOperationException("缺少五槽位搭配目录。");
                var parts = new FiveSlotParts
                {
                    head = catalog.outfit1.parts.head,
                    top = catalog.outfit2.parts.top,
                    gloves = catalog.outfit1.parts.gloves,
                    pants = catalog.outfit2.parts.pants,
                    shoes = catalog.outfit1.parts.shoes,
                };
                result = FiveSlotRuntimeAssembler.Build(catalog.subjectSkeletonPrefab, parts, null,
                    "12121", out FiveSlotBuildReport report);
                result.SetActive(true);
                var renderer = result.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Single(value => value.enabled && value.sharedMesh != null);
                AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath("Assets/CCCCC/animate/Run Forward.fbx")
                    .OfType<AnimationClip>().First(value => !value.name.StartsWith("__preview__", StringComparison.Ordinal));
                clip.SampleAnimation(result, clip.length * 0.42f);
                Capture(result, renderer, Vector3.forward, Root + "/Validation/视觉验证_12121_Run_Z正.png");
                Capture(result, renderer, Vector3.back, Root + "/Validation/视觉验证_12121_Run_Z反.png");
                File.WriteAllText(Absolute(Root + "/Validation/视觉验证_12121.txt"), report.ToString());
                AssetDatabase.Refresh();
                Debug.Log("FIVE_SLOT_VISUAL_CAPTURE_PASS " + report);
            }
            catch (Exception exception)
            {
                File.WriteAllText(Absolute(Root + "/Validation/视觉验证问题_自动生成.txt"), exception.ToString());
                AssetDatabase.Refresh();
                Debug.LogException(exception);
            }
            finally
            {
                if (result != null) UnityEngine.Object.DestroyImmediate(result);
            }
        }

        static void Capture(GameObject result, SkinnedMeshRenderer renderer, Vector3 viewDirection, string output)
        {
            const int layer = 31;
            foreach (Transform value in result.GetComponentsInChildren<Transform>(true)) value.gameObject.layer = layer;
            Bounds bounds = BakedBounds(renderer);
            var cameraObject = new GameObject("FiveSlotCaptureCamera") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
            var lightObject = new GameObject("FiveSlotCaptureLight") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
            var fillObject = new GameObject("FiveSlotCaptureFill") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
            var renderTexture = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(1024, 1024, TextureFormat.RGB24, false);
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.cullingMask = 1 << layer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.055f, 0.055f, 0.065f, 1f);
                camera.orthographic = true;
                camera.orthographicSize = Mathf.Max(0.5f, bounds.extents.y * 1.12f);
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 30f;
                camera.transform.position = bounds.center + viewDirection.normalized * 6f;
                camera.transform.LookAt(bounds.center + Vector3.up * bounds.extents.y * 0.02f);
                camera.targetTexture = renderTexture;

                var key = lightObject.AddComponent<Light>();
                key.type = LightType.Directional;
                key.intensity = 1.25f;
                key.cullingMask = 1 << layer;
                lightObject.transform.rotation = Quaternion.Euler(35f, -35f, 0f);
                var fill = fillObject.AddComponent<Light>();
                fill.type = LightType.Directional;
                fill.intensity = 0.65f;
                fill.cullingMask = 1 << layer;
                fillObject.transform.rotation = Quaternion.Euler(20f, 145f, 0f);

                camera.Render();
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0, 0, 1024, 1024), 0, 0);
                texture.Apply();
                RenderTexture.active = previous;
                File.WriteAllBytes(Absolute(output), texture.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
                UnityEngine.Object.DestroyImmediate(fillObject);
            }
        }

        static Bounds BakedBounds(SkinnedMeshRenderer renderer)
        {
            var mesh = new Mesh();
            try
            {
                renderer.BakeMesh(mesh, true);
                Bounds local = mesh.bounds;
                Vector3[] corners = new Vector3[8];
                int index = 0;
                for (int x = -1; x <= 1; x += 2)
                    for (int y = -1; y <= 1; y += 2)
                        for (int z = -1; z <= 1; z += 2)
                            corners[index++] = renderer.transform.TransformPoint(local.center +
                                Vector3.Scale(local.extents, new Vector3(x, y, z)));
                var bounds = new Bounds(corners[0], Vector3.zero);
                foreach (Vector3 corner in corners) bounds.Encapsulate(corner);
                return bounds;
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        static string Absolute(string path) => Path.Combine(Directory.GetCurrentDirectory(),
            path.Replace('/', Path.DirectorySeparatorChar));
    }
}
#endif
