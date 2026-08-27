#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    /// <summary>为单个 SkinnedMeshRenderer 生成并缓存独立正面缩略图。</summary>
    public sealed class PartThumbnailCache : IDisposable
    {
        readonly Dictionary<string, Texture2D> cache = new();

        public Texture2D Get(ChimeraPartSelection item)
        {
            if (item?.prefab == null) return null;
            string key = AssetDatabase.GetAssetPath(item.prefab) + "|" + item.rendererPath;
            if (cache.TryGetValue(key, out var texture) && texture != null) return texture;
            texture = Render(item);
            cache[key] = texture;
            return texture;
        }

        public void Clear()
        {
            foreach (var texture in cache.Values)
                if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
            cache.Clear();
        }

        public void Dispose() => Clear();

        static Texture2D Render(ChimeraPartSelection item)
        {
            var utility = new PreviewRenderUtility(true);
            GameObject instance = null;
            try
            {
                instance = UnityEngine.Object.Instantiate(item.prefab);
                instance.hideFlags = HideFlags.HideAndDontSave;
                SkinnedMeshRenderer selected = null;
                foreach (var renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    bool match = ChimeraBuildEngine.RelativeRendererPath(instance.transform, renderer.transform) == item.rendererPath;
                    renderer.enabled = match;
                    if (match) selected = renderer;
                }
                if (selected == null) return null;

                AlignFront(instance);
                utility.AddSingleGO(instance);
                utility.cameraFieldOfView = 28f;
                utility.camera.clearFlags = CameraClearFlags.Color;
                utility.camera.backgroundColor = new Color(.055f, .06f, .07f, 1f);
                utility.lights[0].intensity = 1.3f;
                utility.lights[0].transform.rotation = Quaternion.Euler(35, 35, 0);
                utility.lights[1].intensity = .65f;
                utility.lights[1].transform.rotation = Quaternion.Euler(340, 210, 0);
                utility.ambientColor = Color.gray * .65f;

                Bounds bounds = selected.bounds;
                float radius = Mathf.Max(.01f, bounds.extents.magnitude);
                float distance = radius / Mathf.Tan(utility.cameraFieldOfView * .5f * Mathf.Deg2Rad) * 1.18f;
                utility.camera.transform.position = bounds.center + Vector3.back * distance;
                utility.camera.transform.rotation = Quaternion.identity;
                utility.camera.nearClipPlane = Mathf.Max(.001f, distance - radius * 1.6f);
                utility.camera.farClipPlane = distance + radius * 3f;

                Rect rect = new Rect(0, 0, 192, 192);
                utility.BeginPreview(rect, GUIStyle.none);
                utility.Render(true);
                Texture rendered = utility.EndPreview();
                var copy = new Texture2D(192, 192, TextureFormat.RGBA32, false) { name = "WardrobePartPreview" };
                Graphics.CopyTexture(rendered, copy);
                return copy;
            }
            catch (Exception e)
            {
                Debug.LogWarning("生成部件缩略图失败：" + e.Message, item.prefab);
                return null;
            }
            finally
            {
                if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
                utility.Cleanup();
            }
        }

        static void AlignFront(GameObject value)
        {
            Vector3 front = ChimeraBuildEngine.DetectFront(value);
            front.y = 0;
            if (front.sqrMagnitude > .001f)
                value.transform.rotation = Quaternion.FromToRotation(front.normalized, Vector3.back) * value.transform.rotation;
        }
    }
}
#endif
