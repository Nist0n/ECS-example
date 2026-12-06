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
    /// Fixed/PrePhysics, after <see cref="FlowFieldSystem"/>. Converts each rock's flow-field cell
    /// direction into a <see cref="PhysicsVelocity"/>.
    /// <para>
    /// The rock steers at the centre of the next cell instead of following the raw 8-way vector, so it
    /// stays inside the free corridor and cannot drift into a box collider. If its own cell is blocked
    /// (it grazed an obstacle corner) or has no flow, it retreats toward the nearest walkable cell that
    /// does have a direction — never straight at the mower, which is what wedged rocks between two
    /// obstacles. AGENTS.md §4.3.
    /// </para>
    /// </summary>
    [UpdateInGroup(typeof(PrePhysicsSystemGroup))]
    [UpdateAfter(typeof(FlowFieldSystem))]
    public partial struct RockMoveSystem : ISystem
    {
        /// <summary>Rocks halt at this XZ distance so they ring the mower instead of climbing onto it.</summary>
        const float StopDistance = 2.2f;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ObstacleGridData>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<Rock>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var grid = SystemAPI.GetSingleton<ObstacleGridData>();
            if (grid.HasFlow == 0)
                return;

            var playerPosition = SystemAPI.GetComponent<LocalTransform>(
                SystemAPI.GetSingletonEntity<PlayerTag>()).Position;

            var job = new RockMoveJob
            {
                Blocked = grid.Blocked.AsReadOnly(),
                Flow = grid.Flow.AsReadOnly(),
                Size = grid.Size,
                Origin = grid.Origin,
                CellSize = grid.CellSize,
                PlayerPosition = playerPosition,
                StopDistance = StopDistance,
                Time = SystemAPI.Time.DeltaTime
            };

            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct RockMoveJob : IJobEntity
        {
            const byte NoDirection = 255;
            const int MaxEscapeRadius = 6;

            /// <summary>Physics velocity below this (m/s) while far from the mower counts as "wedged".</summary>
            const float StuckVelocityThreshold = 0.5f;

            /// <summary>Magnitude of the tangential push applied to a wedged rock (m/s).</summary>
            const float StuckNudgeStrength = 1.2f;

            /// <summary>How often (seconds) the nudge direction flips, so a wedged rock tries both sides.</summary>
            const float NudgeFlipInterval = 0.5f;

            public NativeArray<byte>.ReadOnly Blocked;
            public NativeArray<byte>.ReadOnly Flow;
            public int2 Size;
            public float2 Origin;
            public float CellSize;
            public float3 PlayerPosition;
            public float StopDistance;
            public float Time;

            void Execute(in Rock rock, in LocalTransform transform, ref PhysicsVelocity velocity)
            {
                if (math.distance(transform.Position.xz, PlayerPosition.xz) < StopDistance)
                {
                    velocity.Linear = float3.zero;
                    velocity.Angular = float3.zero;
                    return;
                }

                float2 position = transform.Position.xz;
                int2 cell = ToCell(position);

                float2 target;
                if (IsFree(cell) && FlowAt(cell) != NoDirection)
                {
                    // Own cell is walkable: aim at the centre of the neighbour the flow points to.
                    target = CellCenter(cell) + Decode(FlowAt(cell)) * CellSize;
                }
                else if (TryFindEscapeTarget(cell, out target))
                {
                    // Blocked / dead end: back out toward the closest walkable cell with a direction.
                }
                else
                {
                    // Nothing walkable nearby (should not happen): fall back to a straight push.
                    target = PlayerPosition.xz;
                }

                float2 delta = target - position;
                float2 heading = math.lengthsq(delta) > 1e-6f ? math.normalize(delta) : float2.zero;
                float2 desired = heading * rock.Speed;

                // Anti-wedging: velocity.Linear is what the body actually had after the last physics
                // step. If it is nearly zero while the rock is far from the mower, contact forces
                // (normally friction in a narrow gap between two obstacles) are pinning it. Add a
                // small tangential push so the rock slides out of the wedge; the sign is deterministic
                // per rock and flips periodically so it tries both sides.
                if (math.length(velocity.Linear.xz) < StuckVelocityThreshold &&
                    math.length(heading) > 0.5f)
                {
                    float2 tangential = new float2(-heading.y, heading.x);
                    desired += tangential * NudgeSign(rock, Time) * StuckNudgeStrength;
                }

                velocity.Linear = new float3(desired.x, 0f, desired.y);
                velocity.Angular = float3.zero;
            }

            static float NudgeSign(in Rock rock, float time)
            {
                // Deterministic per rock (hash of spawn position and speed); flips over time.
                uint h = math.hash(new uint3(
                    (uint)math.floor(rock.SpawnPosition.x * 41f),
                    (uint)math.floor(rock.SpawnPosition.z * 43f),
                    (uint)math.floor(rock.Speed * 100f)));
                bool baseDirection = ((h >> 7) & 1u) == 0u;
                uint ticks = (uint)math.floor(time / NudgeFlipInterval);
                if ((ticks & 1u) != 0u)
                    baseDirection = !baseDirection;
                return baseDirection ? -1f : 1f;
            }

            bool TryFindEscapeTarget(int2 cell, out float2 target)
            {
                int bestScore = int.MaxValue;
                int2 bestCell = cell;
                bool found = false;

                for (int radius = 1; radius <= MaxEscapeRadius; radius++)
                {
                    for (int z = cell.y - radius; z <= cell.y + radius; z++)
                    for (int x = cell.x - radius; x <= cell.x + radius; x++)
                    {
                        if (x < 0 || z < 0 || x >= Size.x || z >= Size.y)
                            continue;
                        if (math.max(math.abs(x - cell.x), math.abs(z - cell.y)) != radius)
                            continue;

                        int2 candidate = new int2(x, z);
                        if (!IsFree(candidate) || FlowAt(candidate) == NoDirection)
                            continue;

                        int2 delta = candidate - cell;
                        int score = delta.x * delta.x + delta.y * delta.y;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestCell = candidate;
                            found = true;
                        }
                    }

                    // Nearest ring wins; don't look further if this ring produced a candidate.
                    if (found)
                        break;
                }

                target = CellCenter(bestCell);
                return found;
            }

            int2 ToCell(float2 position)
            {
                int2 cell = (int2)math.floor((position - Origin) / CellSize);
                return math.clamp(cell, int2.zero, Size - 1);
            }

            float2 CellCenter(int2 cell) => Origin + ((float2)cell + 0.5f) * CellSize;

            bool IsFree(int2 cell) => Blocked[cell.y * Size.x + cell.x] == 0;

            byte FlowAt(int2 cell) => Flow[cell.y * Size.x + cell.x];

            static float2 Decode(byte direction)
            {
                float dx = (direction % 3) - 1;
                float dz = (direction / 3) - 1;
                float2 value = new float2(dx, dz);
                float length = math.length(value);
                return length > 1e-4f ? value / length : float2.zero;
            }
        }
    }
}
