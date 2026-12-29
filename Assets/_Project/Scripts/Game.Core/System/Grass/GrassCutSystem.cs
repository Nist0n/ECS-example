using Game.Core.Components;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep. Uses the baked <see cref="GrassBladeZone"/> (from the user-created collider
    /// holder) to switch every grass tuft inside the mower's blade zone to the dead state:
    /// <see cref="GrassDead"/> on, idle/flee off. <see cref="GrassDeadSystem"/> runs afterwards
    /// and records + removes the cut tufts.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(GrassSpawnSystem))]
    [UpdateBefore(typeof(GrassIdleSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct GrassCutSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<Grass>();
            state.RequireForUpdate<GrassBladeZone>();
            state.RequireForUpdate<PlayerTag>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var zone = SystemAPI.GetSingleton<GrassBladeZone>();
            var player = SystemAPI.GetComponent<LocalTransform>(SystemAPI.GetSingletonEntity<PlayerTag>());

            var job = new GrassCutJob
            {
                Zone = zone,
                PlayerPosition = player.Position.xz,
                PlayerRotation = player.Rotation,
                IdleLookup = SystemAPI.GetComponentLookup<GrassIdle>(false),
                FleeLookup = SystemAPI.GetComponentLookup<GrassFlee>(false),
                DeadLookup = SystemAPI.GetComponentLookup<GrassDead>(false)
            };

            // Writes enableable bits inside chunks; single-threaded avoids races within a chunk.
            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct GrassCutJob : IJobEntity
        {
            public GrassBladeZone Zone;
            public float2 PlayerPosition;
            public quaternion PlayerRotation;

            public ComponentLookup<GrassIdle> IdleLookup;
            public ComponentLookup<GrassFlee> FleeLookup;
            public ComponentLookup<GrassDead> DeadLookup;

            void Execute(Entity entity, ref LocalTransform transform, in Grass grass)
            {
                if (DeadLookup.IsComponentEnabled(entity))
                    return;

                if (!Zone.Contains(transform.Position.xz, PlayerPosition, PlayerRotation))
                    return;

                DeadLookup.SetComponentEnabled(entity, true);
                IdleLookup.SetComponentEnabled(entity, false);
                FleeLookup.SetComponentEnabled(entity, false);
            }
        }
    }
}
