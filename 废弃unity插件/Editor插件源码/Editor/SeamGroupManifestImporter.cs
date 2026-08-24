#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    [ScriptedImporter(1, "seamgroups")]
    public sealed class SeamGroupManifestImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext context)
        {
            string json=File.ReadAllText(context.assetPath);
            var data=JsonUtility.FromJson<SeamGroupManifest>(json);
            if(data==null||data.schema!="SeamGroupManifest")throw new InvalidOperationException("Invalid SeamGroupManifest: "+context.assetPath);
            var asset=ScriptableObject.CreateInstance<SeamGroupManifestAsset>();asset.name=Path.GetFileNameWithoutExtension(context.assetPath);asset.sourceJson=json;asset.data=data;
            context.AddObjectToAsset("manifest",asset);context.SetMainObject(asset);
        }
    }
}
#endif
