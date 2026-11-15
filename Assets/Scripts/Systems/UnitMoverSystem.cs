using Authoring;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace Systems
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(StaminaSystem))]
    internal partial struct UnitMoverSystem : ISystem
    {
        private EntityQuery _unitsQuery;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CCursor>();
            
            _unitsQuery = SystemAPI.QueryBuilder()
                .WithAll<LocalTransform, CMoveSpeed, CSpeedField, CSpeedBoost,
                         PhysicsVelocity, CStamina, Exhausted>()
                .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState)
                .Build();
        }
        
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new UnitMoverJob
            {
                DeltaTime = SystemAPI.Time.DeltaTime,
                TargetPosition = SystemAPI.GetSingleton<CCursor>().GroundPosition,
            };

            state.Dependency = job.ScheduleParallel(_unitsQuery, state.Dependency);
        }

        [BurstCompile]
        public partial struct UnitMoverJob : IJobEntity
        {
            private const float StopDistanceSq = 0.5f;

            public float DeltaTime;
            public float3 TargetPosition;

            public void Execute(
                ref LocalTransform transform,
                in CMoveSpeed moveSpeed,
                in CSpeedField speedField,
                in CSpeedBoost speedBoost,
                ref PhysicsVelocity velocity,
                ref CStamina stamina,
                EnabledRefRW<Exhausted> exhausted)
            {
                float3 toTarget = TargetPosition - transform.Position;
                float distSq = math.lengthsq(toTarget);

                if (exhausted.ValueRO || distSq < StopDistanceSq)
                {
                    velocity.Linear = float3.zero;
                    velocity.Angular = float3.zero;
                    return;
                }

                float3 direction = toTarget * math.rsqrt(distSq);
                
                float speed = moveSpeed.Speed * speedField.Multiplier * speedBoost.Multiplier;

                transform.Rotation = quaternion.LookRotationSafe(direction, math.up());
                velocity.Linear = direction * speed;
                velocity.Angular = float3.zero;

                stamina.Current -= stamina.DrainPerSecond * DeltaTime;
            }
        }
    }
}
