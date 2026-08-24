using UnityEngine;

namespace Wasteland.Wardrobe
{
    public sealed class WardrobeDemo : MonoBehaviour
    {
        public WardrobeController wardrobe;
        public WardrobeItem redTop;
        public WardrobeItem redPants;
        public WardrobeItem greenPants;

        void Start()
        {
            wardrobe.Equip(redTop);
            wardrobe.Equip(redPants);
        }

        [ContextMenu("换成绿裤子")]
        public void EquipGreenPants() => wardrobe.Equip(greenPants);

        [ContextMenu("换回红裤子")]
        public void EquipRedPants() => wardrobe.Equip(redPants);
    }
}
