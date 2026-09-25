using Authoring;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using static MB.MousePosition;

namespace Systems
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(StaminaSystem))]
    internal partial struct UnitMoverSystem : ISystem
    {
        private const float StopDistanceSq = 0.5f;

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            float dt = SystemAPI.Time.DeltaTime;
            float3 targetPos = Instance.GetPosition();
            
            foreach (var (transform, moveSpeed, velocity, stamina, exhausted) in
                     SystemAPI.Query<RefRW<LocalTransform>, RefRO<CMoveSpeed>,
                                     RefRW<PhysicsVelocity>, RefRW<CStamina>, EnabledRefRW<Exhausted>>()
                         .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState))
            {
                float3 toTarget = targetPos - transform.ValueRO.Position;
                float distSq = math.lengthsq(toTarget);

                if (exhausted.ValueRO || distSq < StopDistanceSq)
                {
                    velocity.ValueRW.Linear = float3.zero; 
                    velocity.ValueRW.Angular = float3.zero;
                    continue;                              
                }
                
                float3 direction = toTarget * math.rsqrt(distSq);

                transform.ValueRW.Rotation = quaternion.LookRotationSafe(direction, math.up());
                velocity.ValueRW.Linear = direction * moveSpeed.ValueRO.Speed;
                velocity.ValueRW.Angular = float3.zero;

                stamina.ValueRW.Current -= stamina.ValueRO.DrainPerSecond * dt;
            }
        }
    }
}
