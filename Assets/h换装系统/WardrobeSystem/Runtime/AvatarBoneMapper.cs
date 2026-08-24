using System.Collections.Generic;
using UnityEngine;

namespace Wasteland.Wardrobe
{
    public static class AvatarBoneMapper
    {
        /// <summary>优先以 Unity Humanoid Avatar 的 HumanBodyBones 语义映射，扩展骨回退名称映射。</summary>
        public static Dictionary<Transform, Transform> Build(Animator source, Animator target,
            Transform targetSkeletonRoot, out int avatarMapped, out int nameMapped)
        {
            var result=new Dictionary<Transform,Transform>();avatarMapped=0;nameMapped=0;
            if(source!=null&&target!=null&&source.avatar!=null&&target.avatar!=null&&source.avatar.isHuman&&target.avatar.isHuman)
            {
                for(int i=0;i<(int)HumanBodyBones.LastBone;i++)
                {
                    var bone=(HumanBodyBones)i;Transform from=source.GetBoneTransform(bone),to=target.GetBoneTransform(bone);
                    if(from!=null&&to!=null&&!result.ContainsKey(from)){result.Add(from,to);avatarMapped++;}
                }
            }
            var names=new Dictionary<string,Transform>(System.StringComparer.OrdinalIgnoreCase);
            foreach(var t in targetSkeletonRoot.GetComponentsInChildren<Transform>(true))
            {string key=WardrobeController.NormalizeBoneName(t.name);if(!names.ContainsKey(key))names.Add(key,t);}
            foreach(var from in source!=null?source.GetComponentsInChildren<Transform>(true):new Transform[0])
            {
                if(result.ContainsKey(from))continue;
                if(names.TryGetValue(WardrobeController.NormalizeBoneName(from.name),out var to)){result.Add(from,to);nameMapped++;}
            }
            return result;
        }
    }
}
