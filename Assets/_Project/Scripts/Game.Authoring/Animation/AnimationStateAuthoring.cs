using Game.Core.Components;
using Unity.Entities;
using UnityEngine;

namespace Game.Authoring
{
    public class AnimationStateAuthoring : MonoBehaviour
    {
        public class AnimationStateBaker : Baker<AnimationStateAuthoring>
        {
            public override void Bake(AnimationStateAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(entity, new Game.Core.Components.AnimationState
                {
                    CurrentClipID = 0,
                    Time = 0,
                    Speed = 1f
                });
            }
        }
    }
}
