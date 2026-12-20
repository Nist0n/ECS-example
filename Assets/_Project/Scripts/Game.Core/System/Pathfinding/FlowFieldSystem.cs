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
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    [UpdateAfter(typeof(PlayerControlSystem))]
    public partial struct FlowFieldSystem : ISystem
    {
        const byte NoDirection = 255;
        const int StraightCost = 10;
        const int DiagonalCost = 14;

        // Direction codes: 0=+X, 1=-X, 2=+Z, 3=-Z, 4=+X+Z, 5=+X-Z, 6=-X+Z, 7=-X-Z.
        NativeArray<int> m_Distance;
        NativeArray<int> m_Heap;
        NativeArray<int> m_HeapPos;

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
            playerCell = math.clamp(playerCell, int2.zero, size - 1);

            if (grid.ValueRO.FlowValid != 0 && math.all(grid.ValueRO.PlayerCell == playerCell))
                return;

            var blocked = grid.ValueRO.Blocked;
            var flow = grid.ValueRO.Flow;
            int count = size.x * size.y;

            if (!m_Distance.IsCreated || m_Distance.Length != count)
            {
                if (m_Distance.IsCreated) m_Distance.Dispose();
                if (m_Heap.IsCreated) m_Heap.Dispose();
                if (m_HeapPos.IsCreated) m_HeapPos.Dispose();
                m_Distance = new NativeArray<int>(count, Allocator.Persistent);
                m_Heap = new NativeArray<int>(count, Allocator.Persistent);
                m_HeapPos = new NativeArray<int>(count, Allocator.Persistent);
            }

            for (int i = 0; i < count; i++)
            {
                m_Distance[i] = int.MaxValue;
                flow[i] = NoDirection;
                m_HeapPos[i] = -1;
            }

            int playerIndex = playerCell.y * size.x + playerCell.x;
            int heapCount = 0;

            m_Distance[playerIndex] = 0;
            HeapPush(playerIndex, ref heapCount);

            // Dijkstra from the player cell. The start cell is always explored even if its
            // centre is blocked: the player's body may sit near an inflated cell centre.
            while (heapCount > 0)
            {
                int index = HeapPop(ref heapCount);
                int cx = index % size.x;
                int cz = index / size.x;
                int baseDistance = m_Distance[index];

                // 4 straight neighbours.
                TryRelax(cx + 1, cz, baseDistance + StraightCost, size, blocked, ref heapCount);
                TryRelax(cx - 1, cz, baseDistance + StraightCost, size, blocked, ref heapCount);
                TryRelax(cx, cz + 1, baseDistance + StraightCost, size, blocked, ref heapCount);
                TryRelax(cx, cz - 1, baseDistance + StraightCost, size, blocked, ref heapCount);

                // 4 diagonal neighbours. A diagonal step is only allowed when both orthogonal
                // cells touching the corner are free, so the rock does not clip an obstacle.
                int diagonalDistance = baseDistance + DiagonalCost;
                TryRelaxDiagonal(cx, cz, 1, 1, diagonalDistance, size, blocked, ref heapCount);
                TryRelaxDiagonal(cx, cz, 1, -1, diagonalDistance, size, blocked, ref heapCount);
                TryRelaxDiagonal(cx, cz, -1, 1, diagonalDistance, size, blocked, ref heapCount);
                TryRelaxDiagonal(cx, cz, -1, -1, diagonalDistance, size, blocked, ref heapCount);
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
        }

        void TryRelax(
            int nx, int nz, int newDistance,
            int2 size, NativeArray<byte> blocked, ref int heapCount)
        {
            if (nx < 0 || nz < 0 || nx >= size.x || nz >= size.y)
                return;

            int neighbour = nz * size.x + nx;
            if (blocked[neighbour] != 0)
                return;

            if (newDistance >= m_Distance[neighbour])
                return;

            m_Distance[neighbour] = newDistance;
            HeapPush(neighbour, ref heapCount);
        }

        void TryRelaxDiagonal(
            int x, int z, int dx, int dz, int newDistance,
            int2 size, NativeArray<byte> blocked, ref int heapCount)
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
            HeapPush(neighbour, ref heapCount);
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

        // Indexed binary min-heap keyed by m_Distance. m_HeapPos[cell] == -1 means the cell is
        // not currently in the heap; m_HeapPos[cell] == its position otherwise.
        void HeapPush(int cell, ref int heapCount)
        {
            int pos = m_HeapPos[cell];
            if (pos < 0)
            {
                pos = heapCount;
                heapCount++;
            }

            int cellDistance = m_Distance[cell];
            while (pos > 0)
            {
                int parent = (pos - 1) >> 1;
                int parentCell = m_Heap[parent];
                if (m_Distance[parentCell] <= cellDistance)
                    break;

                m_Heap[pos] = parentCell;
                m_HeapPos[parentCell] = pos;
                pos = parent;
            }

            m_Heap[pos] = cell;
            m_HeapPos[cell] = pos;
        }

        int HeapPop(ref int heapCount)
        {
            int minCell = m_Heap[0];
            m_HeapPos[minCell] = -1;

            heapCount--;
            if (heapCount == 0)
                return minCell;

            int movedCell = m_Heap[heapCount];
            int movedDistance = m_Distance[movedCell];

            int pos = 0;
            while (true)
            {
                int left = pos * 2 + 1;
                if (left >= heapCount)
                    break;

                int right = left + 1;
                int child = left;
                if (right < heapCount &&
                    m_Distance[m_Heap[right]] < m_Distance[m_Heap[left]])
                {
                    child = right;
                }

                if (m_Distance[m_Heap[child]] >= movedDistance)
                    break;

                m_Heap[pos] = m_Heap[child];
                m_HeapPos[m_Heap[pos]] = pos;
                pos = child;
            }

            m_Heap[pos] = movedCell;
            m_HeapPos[movedCell] = pos;
            return minCell;
        }

        public void OnDestroy(ref SystemState state)
        {
            if (m_Distance.IsCreated) m_Distance.Dispose();
            if (m_Heap.IsCreated) m_Heap.Dispose();
            if (m_HeapPos.IsCreated) m_HeapPos.Dispose();
        }
    }
}
