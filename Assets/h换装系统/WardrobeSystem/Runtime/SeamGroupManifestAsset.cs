using System;
using UnityEngine;

namespace Wasteland.Wardrobe
{
    public sealed class SeamGroupManifestAsset : ScriptableObject
    {
        public string sourceJson;
        public SeamGroupManifest data;
    }
    [Serializable] public sealed class SeamGroupManifest { public string schema; public int schema_version; public string @object; public string mesh; public string reference_bone; public string uv_channel; public SeamGroupRecord[] groups; }
    [Serializable] public sealed class SeamGroupRecord { public string name; public string base_name; public int role; public int count; public string order_method; public SeamGroupPoint[] points; }
    [Serializable] public sealed class SeamGroupPoint { public int id; public int vertex_index_blender; public float[] object_local; public float[] reference_bone_local; }
}
