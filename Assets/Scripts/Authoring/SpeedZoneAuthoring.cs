using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Authoring
{
    public enum SpeedZoneMode : byte
    {
        Accelerate = 0,
        Decelerate = 1,
    }

    [RequireComponent(typeof(SphereCollider))]
    public class SpeedZoneAuthoring : MonoBehaviour
    {
        public SpeedZoneMode mode = SpeedZoneMode.Accelerate;
        
        public float multiplier = 2.5f;
        public float duration = 1.5f;
        public float radius = 5f;

        private void OnValidate()
        {
            SphereCollider sphere = GetComponent<SphereCollider>();
            if (!sphere) return;
            
            sphere.isTrigger = true;
            sphere.radius = radius;
        }

        public class SpeedZoneBaker : Baker<SpeedZoneAuthoring>
        {
            public override void Bake(SpeedZoneAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);

                AddComponent(entity, new CSpeedZone
                {
                    Mode = authoring.mode,
                    Multiplier = math.max(0.01f, authoring.multiplier),
                    Duration = math.max(0f, authoring.duration),
                });
            }
        }
    }

    public struct CSpeedZone : IComponentData
    {
        public SpeedZoneMode Mode;
        public float Multiplier;
        public float Duration;
    }
}
