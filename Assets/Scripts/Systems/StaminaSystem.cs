using Authoring;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace Systems
{
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(UnitMoverSystem))]   // важно: сначала стамина, потом движение
    internal partial struct StaminaSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            float dt = SystemAPI.Time.DeltaTime;

            // ВАЖНО: EnabledRefRW<T> даёт доступ к биту, но source generator превращает его в
            // обычный WithAllRW<T>(), который требует ВКЛЮЧЁННЫЙ компонент. Чтобы видеть и
            // включённые, и выключенные — нужен IgnoreComponentEnabledState.
            foreach (var (stamina, exhausted) in
                     SystemAPI.Query<RefRW<CStamina>, EnabledRefRW<Exhausted>>()
                         .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState))
            {
                if (exhausted.ValueRO)
                {
                    // Восстановление: ровно RecoveryDuration секунд с 0 до Max
                    float rate = stamina.ValueRO.Max / math.max(stamina.ValueRO.RecoveryDuration, 0.0001f);
                    stamina.ValueRW.Current = math.min(stamina.ValueRO.Current + rate * dt, stamina.ValueRO.Max);

                    if (stamina.ValueRO.Current >= stamina.ValueRO.Max)
                    {
                        stamina.ValueRW.Current = stamina.ValueRO.Max;
                        exhausted.ValueRW = false;   // полностью отдохнул → снова может двигаться
                    }
                }
                else if (stamina.ValueRO.Current <= 0f)
                {
                    stamina.ValueRW.Current = 0f;
                    exhausted.ValueRW = true;        // кончилась → recoveryDuration секунд отдыха
                }
            }
        }
    }
}
