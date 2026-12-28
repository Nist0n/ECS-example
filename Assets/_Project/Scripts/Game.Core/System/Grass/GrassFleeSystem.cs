using Game.Core.Components;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before physics, after <see cref="GrassSpawnSystem"/>. Moves every grass tuft
    /// inside <see cref="GrassSpawner.FleeRadius"/> directly away from the mower by editing
    /// <see cref="LocalTransform"/>. Obstacles are avoided through the blocked pathfinding grid:
    /// when the escape direction is blocked, the tuft slides along the obstacle face or a
    /// tangential direction; if every direction is blocked it stays put.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    [UpdateAfter(typeof(GrassSpawnSystem))]
    public partial struct GrassFleeSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<Grass>();
            state.RequireForUpdate<GrassSpawner>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<ObstacleGridData>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var grid = SystemAPI.GetSingleton<ObstacleGridData>();
            var spawner = SystemAPI.GetSingleton<GrassSpawner>();
            var playerPosition = SystemAPI.GetComponent<LocalTransform>(
                SystemAPI.GetSingletonEntity<PlayerTag>()).Position;

            var job = new GrassFleeJob
            {
                Blocked = grid.Blocked.AsReadOnly(),
                Size = grid.Size,
                Origin = grid.Origin,
                CellSize = grid.CellSize,
                PlayerPosition = playerPosition.xz,
                FleeRadius = spawner.FleeRadius,
                DeltaTime = SystemAPI.Time.DeltaTime
            };

            state.Dependency = job.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        public partial struct GrassFleeJob : IJobEntity
        {
            public NativeArray<byte>.ReadOnly Blocked;
            public int2 Size;
            public float2 Origin;
            public float CellSize;
            public float2 PlayerPosition;
            public float FleeRadius;
            public float DeltaTime;

            void Execute(ref LocalTransform transform, in Grass grass)
            {
                float2 position = transform.Position.xz;
                float2 away = position - PlayerPosition;
                float distanceSq = math.lengthsq(away);
                if (distanceSq >= FleeRadius * FleeRadius)
                    return;

                // Exactly under the mower: pick a deterministic direction instead of dividing by 0.
                float2 direction = distanceSq > 1e-8f
                    ? away * math.rsqrt(distanceSq)
                    : new float2(1f, 0f);

                float step = grass.Speed * DeltaTime;
                if (step <= 0f)
                    return;

                float2 next = position + direction * step;
                if (IsFree(next))
                {
                    MoveTo(ref transform, next);
                    return;
                }

                // Slide along the obstacle face when the direct escape path is blocked.
                float2 dx = new float2(direction.x * step, 0f);
                float2 dz = new float2(0f, direction.y * step);
                bool xFree = math.abs(dx.x) > 1e-6f && IsFree(position + dx);
                bool zFree = math.abs(dz.y) > 1e-6f && IsFree(position + dz);

                if (xFree && zFree)
                {
                    MoveTo(ref transform, position + (math.abs(direction.x) >= math.abs(direction.y) ? dx : dz));
                    return;
                }

                if (xFree)
                {
                    MoveTo(ref transform, position + dx);
                    return;
                }

                if (zFree)
                {
                    MoveTo(ref transform, position + dz);
                    return;
                }

                // Corner case: try both tangent directions, breaking ties by position hash.
                float2 tangent = new float2(-direction.y, direction.x) * step;
                bool positiveFree = IsFree(position + tangent);
                bool negativeFree = IsFree(position - tangent);

                if (positiveFree && negativeFree)
                {
                    uint hash = (uint)(math.abs(position.x * 73856093f) + math.abs(position.y * 19349663f));
                    MoveTo(ref transform, position + ((hash & 1u) == 0u ? tangent : -tangent));
                }
                else if (positiveFree)
                {
                    MoveTo(ref transform, position + tangent);
                }
                else if (negativeFree)
                {
                    MoveTo(ref transform, position - tangent);
                }
            }

            void MoveTo(ref LocalTransform transform, float2 position)
            {
                float y = transform.Position.y;
                transform.Position = new float3(position.x, y, position.y);
            }

            bool IsFree(float2 position)
            {
                int2 cell = (int2)math.floor((position - Origin) / CellSize);
                if (cell.x < 0 || cell.y < 0 || cell.x >= Size.x || cell.y >= Size.y)
                    return false;

                return Blocked[cell.y * Size.x + cell.x] == 0;
            }
        }
    }
}
