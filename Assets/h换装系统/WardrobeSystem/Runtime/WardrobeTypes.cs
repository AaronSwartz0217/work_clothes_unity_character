using System;

namespace Wasteland.Wardrobe
{
    // ID 只定义替换区域，不代表最终服装颜色。
    public enum WardrobeSlot { Head, Top, Pants, Shoes, Gloves }

    [Flags]
    public enum BodyRegion
    {
        None = 0,
        Torso = 1 << 0,
        UpperArms = 1 << 1,
        Hips = 1 << 2,
        Legs = 1 << 3,
        Feet = 1 << 4,
        Hands = 1 << 5,
        Head = 1 << 6,
        Hair = 1 << 7
    }
}
