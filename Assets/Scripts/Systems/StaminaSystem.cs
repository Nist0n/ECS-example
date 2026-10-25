using Authoring;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace Systems
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(UnitMoverSystem))]
    internal partial struct StaminaSystem : ISystem
    {
        private EntityQuery _staminaQuery;

        public void OnCreate(ref SystemState state)
        {
            _staminaQuery = SystemAPI.QueryBuilder()
                .WithAll<CStamina, Exhausted>()
                .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState)
                .Build();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new StaminaJob
            {
                DeltaTime = SystemAPI.Time.DeltaTime,
            };

            state.Dependency = job.ScheduleParallel(_staminaQuery, state.Dependency);
        }

        [BurstCompile]
        public partial struct StaminaJob : IJobEntity
        {
            public float DeltaTime;

            public void Execute(ref CStamina stamina, EnabledRefRW<Exhausted> exhausted)
            {
                if (exhausted.ValueRO)
                {
                    float rate = stamina.Max / math.max(stamina.RecoveryDuration, 0.0001f);
                    stamina.Current = math.min(stamina.Current + rate * DeltaTime, stamina.Max);

                    if (stamina.Current >= stamina.Max)
                    {
                        stamina.Current = stamina.Max;
                        exhausted.ValueRW = false;
                    }
                }
                else if (stamina.Current <= 0f)
                {
                    stamina.Current = 0f;
                    exhausted.ValueRW = true;
                }
            }
        }
    }
}
