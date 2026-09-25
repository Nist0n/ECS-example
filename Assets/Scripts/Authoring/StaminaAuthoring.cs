using Unity.Entities;
using UnityEngine;

namespace Authoring
{
    public class StaminaAuthoring : MonoBehaviour
    {
        public float maxStamina = 100f;
        public float recoveryDuration = 4f;
        public float drainPerSecond = 25f;

        public class StaminaBaker : Baker<StaminaAuthoring>
        {
            public override void Bake(StaminaAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);

                AddComponent(entity, new CStamina
                {
                    Current = authoring.maxStamina,
                    Max = authoring.maxStamina,
                    RecoveryDuration = authoring.recoveryDuration,
                    DrainPerSecond = authoring.drainPerSecond,
                });
                
                AddComponent<Exhausted>(entity);
                SetComponentEnabled<Exhausted>(entity, false);
            }
        }
    }

    public struct CStamina : IComponentData
    {
        public float Current;
        public float Max;
        public float RecoveryDuration;
        public float DrainPerSecond;
    }

    public struct Exhausted : IComponentData, IEnableableComponent { }
}
