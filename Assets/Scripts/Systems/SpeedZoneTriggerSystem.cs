using Authoring;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Physics;
using Unity.Physics.Systems;
using UnityEngine;

namespace Systems
{
    [UpdateInGroup(typeof(AfterPhysicsSystemGroup))]
    [BurstCompile]
    internal partial struct SpeedZoneTriggerSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<SimulationSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (SystemAPI.GetSingleton<SimulationSingleton>().Type != SimulationType.UnityPhysics) return;

            var triggerJob = new SpeedZoneTriggerJob
            {
                Zones = SystemAPI.GetComponentLookup<CSpeedZone>(true),
                Boosts = SystemAPI.GetComponentLookup<CSpeedBoost>(),
            };

            state.Dependency = triggerJob.Schedule(SystemAPI.GetSingleton<SimulationSingleton>(), state.Dependency);

            var decayJob = new SpeedBoostDecayJob
            {
                DeltaTime = SystemAPI.Time.DeltaTime,
            };

            state.Dependency = decayJob.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        public struct SpeedZoneTriggerJob : ITriggerEventsJob
        {
            [ReadOnly] public ComponentLookup<CSpeedZone> Zones;
            public ComponentLookup<CSpeedBoost> Boosts;

            public void Execute(TriggerEvent triggerEvent)
            {
                Entity zoneEntity;
                Entity unitEntity;

                if (Zones.HasComponent(triggerEvent.EntityA) && Boosts.HasComponent(triggerEvent.EntityB))
                {
                    zoneEntity = triggerEvent.EntityA;
                    unitEntity = triggerEvent.EntityB;
                }
                else if (Zones.HasComponent(triggerEvent.EntityB) && Boosts.HasComponent(triggerEvent.EntityA))
                {
                    zoneEntity = triggerEvent.EntityB;
                    unitEntity = triggerEvent.EntityA;
                }
                else return;

                CSpeedZone zone = Zones[zoneEntity];
                if (zone.Mode != SpeedZoneMode.Accelerate) return;
                
                Debug.Log("Что-то ускоряет");
                
                Boosts[unitEntity] = new CSpeedBoost
                {
                    Multiplier = zone.Multiplier,
                    Remaining = zone.Duration,
                };
            }
        }

        [BurstCompile]
        public partial struct SpeedBoostDecayJob : IJobEntity
        {
            public float DeltaTime;

            public void Execute(ref CSpeedBoost boost)
            {
                if (boost.Remaining <= 0f) return;

                boost.Remaining -= DeltaTime;
                if (boost.Remaining <= 0f)
                {
                    boost.Remaining = 0f;
                    boost.Multiplier = 1f;
                }
            }
        }
    }
}
