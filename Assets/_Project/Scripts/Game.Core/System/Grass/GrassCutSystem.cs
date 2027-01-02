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
    /// The scan over all grass is throttled to every other FixedStep and rejects distant tufts
    /// with a cheap bounding circle before doing the full local-space zone test.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(ChunkStreamSystem))]
    [UpdateBefore(typeof(GrassIdleSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct GrassCutSystem : ISystem
    {
        const int ScanStride = 2;

        int m_Step;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<Grass>();
            state.RequireForUpdate<GrassBladeZone>();
            state.RequireForUpdate<PlayerTag>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (SystemAPI.GetSingleton<RunState>().Phase != RunPhase.Playing)
                return;

            if ((m_Step++ % ScanStride) != 0)
                return;

            Entity playerEntity = SystemAPI.GetSingletonEntity<PlayerTag>();
            var zoneLookup = SystemAPI.GetComponentLookup<GrassBladeZone>(true);
            GrassBladeZone zone = zoneLookup.TryGetComponent(playerEntity, out var playerZone)
                ? playerZone
                : SystemAPI.GetSingleton<GrassBladeZone>();
            var player = SystemAPI.GetComponent<LocalTransform>(playerEntity);

            // Bounding circle around the zone in world space for the cheap reject. The zone
            // shape dimensions are already in world meters (prefab root scale is not applied
            // to Contains), rotation does not change a bounding radius.
            float3 zoneWorldCenter = player.Position + math.mul(player.Rotation, zone.Center);
            float size = math.max(0f, zone.Size);
            float bound = 0f;
            switch (zone.Shape)
            {
                case GrassBladeShape.Box:
                    bound = math.length(zone.HalfExtents.xz);
                    break;
                case GrassBladeShape.Capsule:
                    bound = math.max(zone.Radius, zone.Height * 0.5f);
                    break;
                default:
                    bound = zone.Radius;
                    break;
            }
            float searchRadius = bound * size;

            var job = new GrassCutJob
            {
                Zone = zone,
                PlayerPosition = player.Position,
                PlayerRotation = player.Rotation,
                ZoneCenterXZ = zoneWorldCenter.xz,
                SearchRadiusSq = searchRadius * searchRadius,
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
            public float3 PlayerPosition;
            public quaternion PlayerRotation;
            public float2 ZoneCenterXZ;
            public float SearchRadiusSq;

            public ComponentLookup<GrassIdle> IdleLookup;
            public ComponentLookup<GrassFlee> FleeLookup;
            public ComponentLookup<GrassDead> DeadLookup;

            void Execute(Entity entity, in LocalTransform transform, in Grass grass)
            {
                if (DeadLookup.IsComponentEnabled(entity))
                    return;

                float2 position = transform.Position.xz;
                if (math.lengthsq(position - ZoneCenterXZ) > SearchRadiusSq)
                    return;

                if (!Zone.Contains(position, PlayerPosition, PlayerRotation))
                    return;

                DeadLookup.SetComponentEnabled(entity, true);
                IdleLookup.SetComponentEnabled(entity, false);
                FleeLookup.SetComponentEnabled(entity, false);
            }
        }
    }
}
