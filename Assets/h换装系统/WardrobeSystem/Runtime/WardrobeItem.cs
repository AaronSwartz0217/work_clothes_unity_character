using UnityEngine;

namespace Wasteland.Wardrobe
{
    [CreateAssetMenu(menuName = "Wasteland/Wardrobe Item", fileName = "WardrobeItem")]
    public sealed class WardrobeItem : ScriptableObject
    {
        [Tooltip("唯一且稳定的存档 ID，例如 pants_cargo_olive_01")]
        public string itemId;
        public WardrobeSlot slot;
        [Tooltip("带蒙皮网格的服装 Prefab。允许临时携带 Mixamo 骨架。")]
        public GameObject prefab;
        [Tooltip("只装备 Prefab 中指定路径的 SkinnedMeshRenderer；留空表示装备全部 Renderer。")]
        public string rendererPath;
        [Tooltip("穿上后需要隐藏的角色身体区域。")]
        public BodyRegion coveredBodyRegions;
        [Tooltip("同版型异色材质；不同版型应创建另一件 WardrobeItem。")]
        public Material[] materialVariants;
    }
}
