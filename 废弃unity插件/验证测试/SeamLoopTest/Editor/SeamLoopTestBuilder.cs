#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Wasteland.Wardrobe.SeamTest;

namespace Wasteland.Wardrobe.Editor
{
    public static class SeamLoopTestBuilder
    {
        const string Root = "Assets/h换装系统/SeamLoopTest";
        const string FixturePath = Root + "/Data/Waist72LoopFixture.json";
        const string ScenePath = Root + "/Scenes/Waist72LoopTest.unity";
        const string ReportPath = Root + "/Reports/Waist72LoopTestReport.txt";
        const string PreviewPath = Root + "/Reports/Waist72LoopPreview.png";

        [MenuItem("Tools/Wardrobe/Build Waist72 Loop Test Scene")]
        public static void BuildFromMenu() => BuildAndValidate();

        public static void BuildAndValidate()
        {
            EnsureFolder(Root + "/Scenes"); EnsureFolder(Root + "/Reports");
            AssetDatabase.Refresh();
            var fixtureAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(FixturePath);
            if (fixtureAsset == null) throw new FileNotFoundException("Missing seam fixture", FixturePath);
            var data = JsonUtility.FromJson<SeamLoopFixture>(fixtureAsset.text);
            if (data == null) throw new InvalidDataException("Cannot parse seam fixture");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Waist72_LoopTest");
            var probe = root.AddComponent<SeamLoopProbe>(); probe.fixtureJson = fixtureAsset; probe.tolerance = 0.000002f;
            var material = new Material(Shader.Find("Sprites/Default")); material.name = "SeamLoopDebug";
            Bounds bounds = CalculateBounds(data);
            float width = Mathf.Max(bounds.size.magnitude * 0.004f, 0.00035f);
            CreateLoop(root.transform, "SourceMiddle_39_Green", data.sourceMiddle, new Color(0.05f, 1f, 0.2f), width, material);
            CreateLoop(root.transform, "SourceLower_62_Magenta", data.sourceLower, new Color(1f, 0.1f, 0.85f), width, material);
            CreateLoop(root.transform, "TargetMiddle_72_Cyan", data.targetMiddle, new Color(0.1f, 0.8f, 1f), width * 1.35f, material);
            CreateLoop(root.transform, "TargetLower_72_Yellow", data.targetLower, new Color(1f, 0.8f, 0.05f), width * 0.75f, material);
            for (int i = 0; i < 72; i += 6) CreateSegment(root.transform, $"Pair_{i:00}", data.targetMiddle[i], data.targetLower[i], Color.white, width * 0.45f, material);

            var hips = new GameObject("mixamorig:Hips_TemplateOrigin"); hips.transform.SetParent(root.transform, false);
            var cameraGo = new GameObject("LoopTestCamera"); var camera = cameraGo.AddComponent<Camera>(); camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(0.015f, 0.018f, 0.025f); camera.orthographic = true;
            float radius = Mathf.Max(bounds.extents.x, bounds.extents.y) * 1.35f; camera.orthographicSize = Mathf.Max(radius, 0.05f);
            Vector3 center = bounds.center; cameraGo.transform.position = center + new Vector3(bounds.size.x * 0.75f, -Mathf.Max(bounds.size.y * 2.5f, 0.3f), bounds.size.z * 3f + 0.12f); cameraGo.transform.rotation = Quaternion.LookRotation(center - cameraGo.transform.position, Vector3.up);

            bool passed = probe.ValidateNow(out string report);
            File.WriteAllText(ReportPath, report + $"\nScene: {ScenePath}\nGenerated: {DateTime.Now:O}\n", System.Text.Encoding.UTF8);
            EditorSceneManager.SaveScene(scene, ScenePath);
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null) RenderPreview(camera, PreviewPath);
            else Debug.Log("Seam loop preview skipped: Unity is running with a null graphics device.");
            AssetDatabase.Refresh(); AssetDatabase.SaveAssets();
            Debug.Log(report, root);
            if (!passed) throw new InvalidOperationException(report);
        }

        static void CreateLoop(Transform parent, string name, Vector3[] points, Color color, float width, Material baseMaterial)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false); var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = new Material(baseMaterial) { color = color }; line.startColor = line.endColor = color; line.startWidth = line.endWidth = width; line.useWorldSpace = false; line.loop = true; line.positionCount = points.Length; line.SetPositions(points); line.numCornerVertices = 2; line.numCapVertices = 2;
        }

        static void CreateSegment(Transform parent, string name, Vector3 a, Vector3 b, Color color, float width, Material baseMaterial)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false); var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = new Material(baseMaterial) { color = color }; line.startColor = line.endColor = color; line.startWidth = line.endWidth = width; line.useWorldSpace = false; line.positionCount = 2; line.SetPosition(0, a); line.SetPosition(1, b);
        }

        static Bounds CalculateBounds(SeamLoopFixture data)
        {
            var bounds = new Bounds(data.targetMiddle[0], Vector3.zero);
            foreach (var array in new[] { data.sourceMiddle, data.sourceLower, data.targetMiddle, data.targetLower }) foreach (var point in array) bounds.Encapsulate(point);
            return bounds;
        }

        static void RenderPreview(Camera camera, string assetPath)
        {
            var texture = new RenderTexture(1200, 800, 24, RenderTextureFormat.ARGB32); camera.targetTexture = texture; camera.Render();
            RenderTexture.active = texture; var image = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false); image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0); image.Apply();
            File.WriteAllBytes(assetPath, image.EncodeToPNG()); camera.targetTexture = null; RenderTexture.active = null; UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(texture);
        }

        static void EnsureFolder(string folder)
        {
            string[] parts = folder.Split('/'); string current = parts[0];
            for (int i = 1; i < parts.Length; i++) { string next = current + "/" + parts[i]; if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]); current = next; }
        }
    }
}
#endif
