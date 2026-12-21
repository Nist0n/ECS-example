using Game.Core.Components;
using Unity.Entities;
using UnityEngine;

namespace Game.Authoring
{
    public class AnimationTransitionAuthoring : MonoBehaviour
    {
        public class AnimationTransitionBaker : Baker<AnimationTransitionAuthoring>
        {
            public override void Bake(AnimationTransitionAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(entity, new AnimationTransition
                {
                    Active = 0,
                    NeedsStart = 0
                });
            }
        }
    }
}
