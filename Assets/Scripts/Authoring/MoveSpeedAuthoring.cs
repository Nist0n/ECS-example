using Unity.Entities;
using UnityEngine;

namespace Authoring
{
    public class MoveSpeedAuthoring : MonoBehaviour
    {
        public float speed;

        public class MoveSpeedBaker : Baker<MoveSpeedAuthoring>
        {
            public override void Bake(MoveSpeedAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(entity, new CMoveSpeed
                {
                    Speed = authoring.speed,
                });
            }
        }
    }

    public struct CMoveSpeed : IComponentData
    {
        public float Speed;
    }
}
