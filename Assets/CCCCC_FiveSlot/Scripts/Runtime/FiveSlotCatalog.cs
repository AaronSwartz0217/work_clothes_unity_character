using UnityEngine;

namespace Wasteland.Wardrobe.FiveSlot
{
    [CreateAssetMenu(menuName = "Wasteland Wardrobe/Five Slot Catalog", fileName = "FiveSlotCatalog")]
    public sealed class FiveSlotCatalog : ScriptableObject
    {
        public GameObject subjectSkeletonPrefab;
        public FiveSlotOutfitSet outfit1 = new FiveSlotOutfitSet { displayName = "11111 第一套完整搭配" };
        public FiveSlotOutfitSet outfit2 = new FiveSlotOutfitSet { displayName = "22222 第二套完整搭配" };
    }
}
