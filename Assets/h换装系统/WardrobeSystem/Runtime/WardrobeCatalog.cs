using System.Collections.Generic;
using UnityEngine;

namespace Wasteland.Wardrobe
{
    [CreateAssetMenu(menuName = "Wasteland/Wardrobe Catalog", fileName = "WardrobeCatalog")]
    public sealed class WardrobeCatalog : ScriptableObject
    {
        public WardrobeItem[] items;
        Dictionary<string, WardrobeItem> lookup;

        public bool TryGet(string itemId, out WardrobeItem item)
        {
            if (lookup == null)
            {
                lookup = new Dictionary<string, WardrobeItem>(System.StringComparer.Ordinal);
                if (items != null)
                    foreach (var value in items)
                        if (value != null && !string.IsNullOrWhiteSpace(value.itemId)) lookup[value.itemId] = value;
            }
            return lookup.TryGetValue(itemId, out item);
        }
    }
}
