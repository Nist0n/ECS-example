using Authoring;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace Systems
{
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(UnitMoverSystem))] 
    internal partial struct StaminaSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            float dt = SystemAPI.Time.DeltaTime;

            foreach (var (stamina, exhausted) in
                     SystemAPI.Query<RefRW<CStamina>, EnabledRefRW<Exhausted>>()
                         .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState))
            {
                if (exhausted.ValueRO)
                {
                    float rate = stamina.ValueRO.Max / math.max(stamina.ValueRO.RecoveryDuration, 0.0001f);
                    stamina.ValueRW.Current = math.min(stamina.ValueRO.Current + rate * dt, stamina.ValueRO.Max);

                    if (stamina.ValueRO.Current >= stamina.ValueRO.Max)
                    {
                        stamina.ValueRW.Current = stamina.ValueRO.Max;
                        exhausted.ValueRW = false;  
                    }
                }
                else if (stamina.ValueRO.Current <= 0f)
                {
                    stamina.ValueRW.Current = 0f;
                    exhausted.ValueRW = true;    
                }
            }
        }
    }
}
