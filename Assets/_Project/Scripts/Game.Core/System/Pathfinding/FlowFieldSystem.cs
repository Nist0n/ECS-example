using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before physics. Recomputes the shared flow field (one 8-neighbour Dijkstra
    /// search from the player cell) only when the mower moves to a new grid cell. Straight steps
    /// cost 10, diagonal steps cost 14 (≈√2 × 10), so paths use diagonals where that is shorter
    /// and never cut through obstacle corners. All rocks read the same direction table, so one
    /// search serves every agent.
    /// Uses a bucketed priority queue (Dial's algorithm) instead of a binary heap: edge weights
    /// are small integers (10 and 14), so processing cells in non-decreasing distance order needs
    /// only an array of bucket heads, which is much faster than log(n) heap sift operations.
    /// Rebuilds are also throttled to at most one every other FixedStep while the mower moves
    /// (the mower travels ~0.27 m between rebuilds, smaller than one grid cell).
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    [UpdateAfter(typeof(MowerDeadSystem))]
    public partial struct FlowFieldSystem : ISystem
    {
        const byte NoDirection = 255;
        const int StraightCost = 10;
        const int DiagonalCost = 14;

        // Direction codes: 0=+X, 1=-X, 2=+Z, 3=-Z, 4=+X+Z, 5=+X-Z, 6=-X+Z, 7=-X-Z.
        NativeArray<int> m_Distance;
        NativeArray<int> m_BucketHead;
        NativeArray<int> m_BucketNext;
        NativeArray<int> m_BucketCell;
        int m_MaxBucketUsed;
        int m_RebuildCooldown;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<ObstacleGridData>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<LocalTransform>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (SystemAPI.GetSingleton<RunState>().Phase != RunPhase.Playing)
                return;

            var grid = SystemAPI.GetSingletonRW<ObstacleGridData>();
            var playerPosition = SystemAPI.GetComponent<LocalTransform>(
                SystemAPI.GetSingletonEntity<PlayerTag>()).Position;

            int2 size = grid.ValueRO.Size;
            float2 origin = grid.ValueRO.Origin;
            float cell = grid.ValueRO.CellSize;

            var playerCell = new int2(
                (int)math.floor((playerPosition.x - origin.x) / cell),
                (int)math.floor((playerPosition.z - origin.y) / cell));
            playerCell = math.clamp(playerCell, int2.zero, size - 1);

            if (grid.ValueRO.FlowValid != 0 && math.all(grid.ValueRO.PlayerCell == playerCell))
                return;

            // Throttle while moving: skip one FixedStep between rebuilds.
            if (m_RebuildCooldown > 0)
            {
                m_RebuildCooldown--;
                return;
            }

            var blocked = grid.ValueRO.Blocked;
            var flow = grid.ValueRO.Flow;
            int count = size.x * size.y;

            if (!m_Distance.IsCreated || m_Distance.Length != count)
            {
                if (m_Distance.IsCreated) m_Distance.Dispose();
                if (m_BucketHead.IsCreated) m_BucketHead.Dispose();
                if (m_BucketNext.IsCreated) m_BucketNext.Dispose();
                if (m_BucketCell.IsCreated) m_BucketCell.Dispose();

                m_Distance = new NativeArray<int>(count, Allocator.Persistent);
                // Longest simple path on the grid is at most count * DiagonalCost.
                m_BucketHead = new NativeArray<int>(count * DiagonalCost + 1, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                m_BucketNext = new NativeArray<int>(count * 8 + 16, Allocator.Persistent);
                m_BucketCell = new NativeArray<int>(count * 8 + 16, Allocator.Persistent);
                for (int i = 0; i < m_BucketHead.Length; i++)
                    m_BucketHead[i] = -1;
                m_MaxBucketUsed = 0;
            }

            for (int i = 0; i <= m_MaxBucketUsed; i++)
                m_BucketHead[i] = -1;
            m_MaxBucketUsed = 0;

            for (int i = 0; i < count; i++)
            {
                m_Distance[i] = int.MaxValue;
                flow[i] = NoDirection;
            }

            int playerIndex = playerCell.y * size.x + playerCell.x;
            int pending = 0;
            m_NodeCount = 0;

            m_Distance[playerIndex] = 0;
            BucketPush(playerIndex, 0, ref pending);

            int currentDistance = 0;

            // Bucketed Dijkstra from the player cell. The start cell is always explored even if
            // its centre is blocked: the player's body may sit near an inflated cell centre.
            while (pending > 0)
            {
                while (currentDistance <= m_MaxBucketUsed && m_BucketHead[currentDistance] < 0)
                    currentDistance++;

                if (currentDistance > m_MaxBucketUsed)
                    break;

                int node = m_BucketHead[currentDistance];
                m_BucketHead[currentDistance] = m_BucketNext[node];
                pending--;

                int index = m_BucketCell[node];
                if (m_Distance[index] != currentDistance)
                    continue;

                int cx = index % size.x;
                int cz = index / size.x;
                int baseDistance = currentDistance;

                // 4 straight neighbours.
                TryRelax(cx + 1, cz, baseDistance + StraightCost, size, blocked, ref pending);
                TryRelax(cx - 1, cz, baseDistance + StraightCost, size, blocked, ref pending);
                TryRelax(cx, cz + 1, baseDistance + StraightCost, size, blocked, ref pending);
                TryRelax(cx, cz - 1, baseDistance + StraightCost, size, blocked, ref pending);

                // 4 diagonal neighbours. A diagonal step is only allowed when both orthogonal
                // cells touching the corner are free, so the rock does not clip an obstacle.
                int diagonalDistance = baseDistance + DiagonalCost;
                TryRelaxDiagonal(cx, cz, 1, 1, diagonalDistance, size, blocked, ref pending);
                TryRelaxDiagonal(cx, cz, 1, -1, diagonalDistance, size, blocked, ref pending);
                TryRelaxDiagonal(cx, cz, -1, 1, diagonalDistance, size, blocked, ref pending);
                TryRelaxDiagonal(cx, cz, -1, -1, diagonalDistance, size, blocked, ref pending);
            }

            // Each walkable cell points at the neighbour that gives its shortest path to the
            // player (neighbour distance + step cost == cell distance).
            for (int z = 0; z < size.y; z++)
            for (int x = 0; x < size.x; x++)
            {
                int index = z * size.x + x;
                if (blocked[index] != 0 || index == playerIndex)
                    continue;

                int cellDistance = m_Distance[index];
                if (cellDistance == int.MaxValue)
                    continue;

                int bestTotal = int.MaxValue;
                byte direction = NoDirection;

                for (byte code = 0; code < 8; code++)
                {
                    int2 offset = DirectionOffset(code);
                    int nx = x + offset.x;
                    int nz = z + offset.y;

                    if (!IsFree(nx, nz, size, blocked, playerIndex))
                        continue;

                    if (code >= 4 &&
                        (!IsFree(nx, z, size, blocked, playerIndex) ||
                         !IsFree(x, nz, size, blocked, playerIndex)))
                        continue;

                    int neighbour = nz * size.x + nx;
                    int neighbourDistance = m_Distance[neighbour];
                    if (neighbourDistance == int.MaxValue)
                        continue;

                    int total = neighbourDistance + (code < 4 ? StraightCost : DiagonalCost);
                    if (total < bestTotal)
                    {
                        bestTotal = total;
                        direction = code;
                    }
                }

                if (bestTotal == cellDistance)
                    flow[index] = direction;
            }

            grid.ValueRW.PlayerCell = playerCell;
            grid.ValueRW.FlowValid = 1;
            m_RebuildCooldown = 1;
        }

        int m_NodeCount;

        void BucketPush(int cell, int distance, ref int pending)
        {
            int node = m_NodeCount++;
            m_BucketCell[node] = cell;
            m_BucketNext[node] = m_BucketHead[distance];
            m_BucketHead[distance] = node;
            if (distance > m_MaxBucketUsed)
                m_MaxBucketUsed = distance;
            pending++;
        }

        void TryRelax(
            int nx, int nz, int newDistance,
            int2 size, NativeArray<byte> blocked, ref int pending)
        {
            if (nx < 0 || nz < 0 || nx >= size.x || nz >= size.y)
                return;

            int neighbour = nz * size.x + nx;
            if (blocked[neighbour] != 0)
                return;

            if (newDistance >= m_Distance[neighbour])
                return;

            m_Distance[neighbour] = newDistance;
            BucketPush(neighbour, newDistance, ref pending);
        }

        void TryRelaxDiagonal(
            int x, int z, int dx, int dz, int newDistance,
            int2 size, NativeArray<byte> blocked, ref int pending)
        {
            int nx = x + dx;
            int nz = z + dz;
            if (nx < 0 || nz < 0 || nx >= size.x || nz >= size.y)
                return;

            int neighbour = nz * size.x + nx;
            if (blocked[neighbour] != 0)
                return;

            // No corner cutting: both side cells around the shared corner must be free.
            if (!IsCellFree(x + dx, z, size, blocked) ||
                !IsCellFree(x, z + dz, size, blocked))
                return;

            if (newDistance >= m_Distance[neighbour])
                return;

            m_Distance[neighbour] = newDistance;
            BucketPush(neighbour, newDistance, ref pending);
        }

        static bool IsCellFree(int x, int z, int2 size, NativeArray<byte> blocked)
        {
            if (x < 0 || z < 0 || x >= size.x || z >= size.y)
                return false;
            return blocked[z * size.x + x] == 0;
        }

        static bool IsFree(int x, int z, int2 size, NativeArray<byte> blocked, int playerIndex)
        {
            if (x < 0 || z < 0 || x >= size.x || z >= size.y)
                return false;
            int index = z * size.x + x;
            return index == playerIndex || blocked[index] == 0;
        }

        static int2 DirectionOffset(byte code)
        {
            switch (code)
            {
                case 0: return new int2(1, 0);
                case 1: return new int2(-1, 0);
                case 2: return new int2(0, 1);
                case 3: return new int2(0, -1);
                case 4: return new int2(1, 1);
                case 5: return new int2(1, -1);
                case 6: return new int2(-1, 1);
                case 7: return new int2(-1, -1);
                default: return int2.zero;
            }
        }

        public void OnDestroy(ref SystemState state)
        {
            if (m_Distance.IsCreated) m_Distance.Dispose();
            if (m_BucketHead.IsCreated) m_BucketHead.Dispose();
            if (m_BucketNext.IsCreated) m_BucketNext.Dispose();
            if (m_BucketCell.IsCreated) m_BucketCell.Dispose();
        }
    }
}
