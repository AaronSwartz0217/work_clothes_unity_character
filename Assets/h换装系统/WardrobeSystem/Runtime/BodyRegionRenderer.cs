using UnityEngine;

namespace Wasteland.Wardrobe
{
    public sealed class BodyRegionRenderer : MonoBehaviour
    {
        public BodyRegion region;
        public Renderer targetRenderer;

        void Reset() => targetRenderer = GetComponent<Renderer>();
        public void SetVisible(bool value)
        {
            if (targetRenderer != null) targetRenderer.enabled = value;
        }
    }
}
