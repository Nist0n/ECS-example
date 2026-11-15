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

                AddComponent(entity, new CSpeedField { Multiplier = 1f });
                AddComponent(entity, new CSpeedBoost { Multiplier = 1f, Remaining = 0f });
            }
        }
    }

    public struct CMoveSpeed : IComponentData
    {
        public float Speed;
    }
    
    public struct CSpeedField : IComponentData
    {
        public float Multiplier;
    }
    
    public struct CSpeedBoost : IComponentData
    {
        public float Multiplier;
        public float Remaining;
    }
}
