using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Fixed/PrePhysics. Recomputes the shared flow field (one 8-neighbour BFS from the player cell)
    /// only when the mower moves to a new grid cell. All rocks then follow the same direction table,
    /// which is why a flow field beats per-agent A* for this game (one target, many agents, static
    /// obstacles). AGENTS.md §4.3 / §9.2.
    /// </summary>
    [UpdateInGroup(typeof(PrePhysicsSystemGroup))]
    [UpdateAfter(typeof(PlayerControlSystem))]
    public partial struct FlowFieldSystem : ISystem
    {
        const byte NoDirection = 255;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ObstacleGridData>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<LocalTransform>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var grid = SystemAPI.GetSingletonRW<ObstacleGridData>();
            var playerPosition = SystemAPI.GetComponent<LocalTransform>(
                SystemAPI.GetSingletonEntity<PlayerTag>()).Position;

            int2 size = grid.ValueRO.Size;
            float2 origin = grid.ValueRO.Origin;
            float cell = grid.ValueRO.CellSize;

            var playerCell = new int2(
                (int)math.floor((playerPosition.x - origin.x) / cell),
                (int)math.floor((playerPosition.z - origin.y) / cell));
            playerCell.x = math.clamp(playerCell.x, 0, size.x - 1);
            playerCell.y = math.clamp(playerCell.y, 0, size.y - 1);

            if (grid.ValueRO.HasFlow != 0 && math.all(grid.ValueRO.ComputedPlayerCell == playerCell))
                return;

            var blocked = grid.ValueRO.Blocked;
            var flow = grid.ValueRW.Flow;
            var distance = grid.ValueRW.Dist;
            var queue = grid.ValueRW.Queue;

            int count = size.x * size.y;
            for (int i = 0; i < count; i++)
            {
                distance[i] = ushort.MaxValue;
                flow[i] = NoDirection;
            }

            int playerIndex = playerCell.y * size.x + playerCell.x;
            int head = 0;
            int tail = 0;

            distance[playerIndex] = 0;
            queue[tail++] = playerIndex;

            // BFS over walkable cells (8-neighbour, uniform cost). Diagonal steps are only allowed
            // when both orthogonal cells beside them are free — otherwise the path would squeeze
            // through the shared corner of two obstacles and the rock would clip them in physics.
            while (head < tail)
            {
                int index = queue[head++];
                int cx = index % size.x;
                int cz = index / size.x;
                int nextDistance = distance[index] + 1;

                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                        continue;

                    int nx = cx + dx;
                    int nz = cz + dz;
                    if (nx < 0 || nz < 0 || nx >= size.x || nz >= size.y)
                        continue;

                    int neighbour = nz * size.x + nx;
                    if (blocked[neighbour] != 0)
                        continue;
                    if (dx != 0 && dz != 0)
                    {
                        if (blocked[cz * size.x + nx] != 0 || blocked[nz * size.x + cx] != 0)
                            continue;
                    }
                    if (distance[neighbour] <= nextDistance)
                        continue;

                    distance[neighbour] = (ushort)nextDistance;
                    queue[tail++] = neighbour;
                }
            }

            // Each walkable cell points at its cheapest neighbour (i.e. toward the player).
            // Code = (dz + 1) * 3 + (dx + 1) ∈ [0,8]; 255 = none.
            for (int z = 0; z < size.y; z++)
            for (int x = 0; x < size.x; x++)
            {
                int index = z * size.x + x;
                if (blocked[index] != 0)
                    continue;

                int best = distance[index];
                if (best == ushort.MaxValue || index == playerIndex)
                    continue;

                int bestDx = 0;
                int bestDz = 0;

                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                        continue;

                    int nx = x + dx;
                    int nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= size.x || nz >= size.y)
                        continue;

                    int neighbour = nz * size.x + nx;
                    if (blocked[neighbour] != 0)
                        continue;
                    if (dx != 0 && dz != 0)
                    {
                        // Keep the chosen step consistent with the BFS: no diagonal corner cuts.
                        if (blocked[z * size.x + nx] != 0 || blocked[nz * size.x + x] != 0)
                            continue;
                    }

                    if (distance[neighbour] < best)
                    {
                        best = distance[neighbour];
                        bestDx = dx;
                        bestDz = dz;
                    }
                }

                if (bestDx != 0 || bestDz != 0)
                    flow[index] = (byte)((bestDz + 1) * 3 + (bestDx + 1));
            }

            grid.ValueRW.ComputedPlayerCell = playerCell;
            grid.ValueRW.HasFlow = 1;
        }
    }
}
