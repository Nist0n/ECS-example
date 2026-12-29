using System;
using Game.Core.Components;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before the state systems. Consumes <see cref="MowerDamageRequest"/> buffer
    /// entries, subtracts health and raises Damage/Death flags in
    /// <see cref="MowerStateRequests"/> for the active state system to handle.
    /// External systems can deal damage with <see cref="RequestDamage"/>.
    /// &lt;/summary&gt;
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(MowerIdleSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct MowerDamageSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<MowerHealth>();
        }

        /// <summary>Append a damage request to the mower entity (call from main thread).&lt;/summary&gt;
        public static void RequestDamage(EntityManager entityManager, Entity mower, float amount)
        {
            if (amount <= 0f || !entityManager.HasComponent<MowerDamageRequest>(mower))
                return;

            entityManager.GetBuffer<MowerDamageRequest>(mower).Add(new MowerDamageRequest { Amount = amount });
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new MowerDamageJob
            {
                DeadLookup = SystemAPI.GetComponentLookup<MowerDead>(true)
            };
            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct MowerDamageJob : IJobEntity
        {
            [ReadOnly] public ComponentLookup<MowerDead> DeadLookup;

            void Execute(
                Entity entity,
                ref MowerHealth health,
                ref MowerStateRequests requests,
                DynamicBuffer<MowerDamageRequest> damageBuffer)
            {
                float totalDamage = 0f;
                for (int i = 0; i < damageBuffer.Length; i++)
                    totalDamage += math.max(0f, damageBuffer[i].Amount);
                damageBuffer.Clear();

                if (totalDamage <= 0f || DeadLookup.IsComponentEnabled(entity))
                    return;

                health.Current = math.max(0f, health.Current - totalDamage);
                if (health.Current <= 0f)
                    requests.Death = 1;
                else
                    requests.Damage = 1;
            }
        }
    }
}
