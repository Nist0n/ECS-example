using Authoring;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;

namespace Systems
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(UnitMoverSystem))]
    [BurstCompile]
    internal partial struct SpeedFieldSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PhysicsWorldSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new SpeedFieldJob
            {
                World = SystemAPI.GetSingleton<PhysicsWorldSingleton>().PhysicsWorld.CollisionWorld,
                ZoneLookup = SystemAPI.GetComponentLookup<CSpeedZone>(true),
            };

            state.Dependency = job.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        public partial struct SpeedFieldJob : IJobEntity
        {
            private const float ProbeRadius = 0.05f;

            [ReadOnly] public CollisionWorld World;
            [ReadOnly] public ComponentLookup<CSpeedZone> ZoneLookup;

            public void Execute(ref CSpeedField field, in LocalTransform transform)
            {
                float multiplier = 1f;

                var hits = new NativeList<DistanceHit>(8, Allocator.Temp);
                if (World.OverlapSphere(transform.Position, ProbeRadius, ref hits, CollisionFilter.Default))
                {
                    for (int i = 0; i < hits.Length; i++)
                    {
                        if (!ZoneLookup.TryGetComponent(hits[i].Entity, out CSpeedZone zone)) continue;
                        if (zone.Mode != SpeedZoneMode.Decelerate) continue;
                        Debug.Log("Что-то замедляет");
                        multiplier = math.min(multiplier, zone.Multiplier);
                    }
                }
                hits.Dispose();

                field.Multiplier = multiplier;
            }
        }
    }
}
