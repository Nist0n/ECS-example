using System.Collections.Generic;
using Game.Core.Components;
using Latios.Authoring;
using Latios.Kinemation;
using Latios.Kinemation.Authoring;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Put this on the animated prefab root together with an Animator. The list order defines
    /// clip IDs used by <see cref="AnimationState"/> and <see cref="AnimationUtilities"/>.
    /// </summary>
    public class AnimationClipsAuthoring : MonoBehaviour
    {
        public List<AnimationClip> clips;
    }

    [TemporaryBakingType]
    public struct AnimationClipsSmartBakeItem : ISmartBakeItem<AnimationClipsAuthoring>
    {
        SmartBlobberHandle<SkeletonClipSetBlob> blob;

        public bool Bake(AnimationClipsAuthoring authoring, IBaker baker)
        {
            if ((authoring.clips == null) || (authoring.clips.Count == 0))
                return false;

            for (int i = 0; i < authoring.clips.Count; i++)
            {
                if (authoring.clips[i] == null)
                {
                    Debug.LogWarning($"AnimationClipsAuthoring on '{authoring.name}' has a null clip at index {i}.", authoring);
                    return false;
                }
            }

            _ = baker.GetEntity(TransformUsageFlags.Dynamic);

            var clips = new NativeArray<SkeletonClipConfig>(authoring.clips.Count, Allocator.Temp);

            for (int i = 0; i < authoring.clips.Count; i++)
            {
                clips[i] = new SkeletonClipConfig
                {
                    clip = authoring.clips[i],
                    settings = SkeletonClipCompressionSettings.kDefaultSettings,
                    events = authoring.clips[i].ExtractKinemationClipEvents(Allocator.Temp)
                };
            }

            blob = baker.RequestCreateBlobAsset(baker.GetComponent<Animator>(), clips);
            return true;
        }

        public void PostProcessBlobRequests(EntityManager entityManager, Entity entity)
        {
            entityManager.AddComponentData(entity, new AnimationClipsHolder
            {
                AnimationsReference = blob.Resolve(entityManager)
            });
        }
    }

    public class AnimationClipsBaker : SmartBaker<AnimationClipsAuthoring, AnimationClipsSmartBakeItem>
    {
    }
}
