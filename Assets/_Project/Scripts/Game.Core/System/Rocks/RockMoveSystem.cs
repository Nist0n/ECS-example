using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before physics, after <see cref="FlowFieldSystem"/>. Converts each rock's flow
    /// field direction into a <see cref="PhysicsVelocity"/> aimed at the centre of the next cell.
    /// Steering cell-centre to cell-centre keeps the rock inside the free corridor. Rocks do not
    /// stop in front of the mower: they keep moving until <see cref="RockContactSystem"/> detects
    /// contact and <see cref="RockLifecycleSystem"/> removes them.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    [UpdateAfter(typeof(FlowFieldSystem))]
    public partial struct RockMoveSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<ObstacleGridData>();
            state.RequireForUpdate<Rock>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (SystemAPI.GetSingleton<RunState>().Phase != RunPhase.Playing)
                return;

            var grid = SystemAPI.GetSingleton<ObstacleGridData>();
            if (grid.FlowValid == 0)
                return;

            var job = new RockMoveJob
            {
                Flow = grid.Flow.AsReadOnly(),
                Size = grid.Size,
                Origin = grid.Origin,
                CellSize = grid.CellSize
            };

            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct RockMoveJob : IJobEntity
        {
            const byte NoDirection = 255;

            public NativeArray<byte>.ReadOnly Flow;
            public int2 Size;
            public float2 Origin;
            public float CellSize;

            void Execute(in Rock rock, in LocalTransform transform, ref PhysicsVelocity velocity)
            {
                float2 position = transform.Position.xz;

                int2 cell = ToCell(position);
                byte code = Flow[cell.y * Size.x + cell.x];

                float2 target;
                if (code != NoDirection)
                {
                    target = CellCenter(cell) + Direction(code) * CellSize;
                }
                else
                {
                    // Rock got pushed into a blocked / unreachable cell (e.g. by another rock).
                    // Head for the nearest free cell that has a valid flow direction instead of
                    // pushing straight into the obstacle wall.
                    if (!TryFindNearestFlowCell(cell, out int2 freeCell))
                    {
                        velocity.Linear = float3.zero;
                        velocity.Angular = float3.zero;
                        return;
                    }

                    target = CellCenter(freeCell);
                }

                float2 delta = target - position;
                float2 heading = math.lengthsq(delta) > 1e-6f ? math.normalize(delta) : float2.zero;

                velocity.Linear = new float3(heading.x, 0f, heading.y) * rock.Speed;
                velocity.Angular = float3.zero;
            }

            int2 ToCell(float2 position)
            {
                int2 cell = (int2)math.floor((position - Origin) / CellSize);
                return math.clamp(cell, int2.zero, Size - 1);
            }

            float2 CellCenter(int2 cell) => Origin + ((float2)cell + 0.5f) * CellSize;

            bool TryFindNearestFlowCell(int2 center, out int2 result)
            {
                result = center;
                float bestDistanceSq = float.MaxValue;
                bool found = false;

                const int Radius = 4;
                for (int dz = -Radius; dz <= Radius; dz++)
                for (int dx = -Radius; dx <= Radius; dx++)
                {
                    int2 c = center + new int2(dx, dz);
                    if (c.x < 0 || c.y < 0 || c.x >= Size.x || c.y >= Size.y)
                        continue;

                    if (Flow[c.y * Size.x + c.x] == NoDirection)
                        continue;

                    float distanceSq = (float)(dx * dx + dz * dz);
                    if (distanceSq >= bestDistanceSq)
                        continue;

                    bestDistanceSq = distanceSq;
                    result = c;
                    found = true;
                }

                return found;
            }

            static float2 Direction(byte code)
            {
                switch (code)
                {
                    case 0: return new float2(1f, 0f);
                    case 1: return new float2(-1f, 0f);
                    case 2: return new float2(0f, 1f);
                    case 3: return new float2(0f, -1f);
                    case 4: return new float2(1f, 1f);
                    case 5: return new float2(1f, -1f);
                    case 6: return new float2(-1f, 1f);
                    case 7: return new float2(-1f, -1f);
                    default: return float2.zero;
                }
            }
        }
    }
}
