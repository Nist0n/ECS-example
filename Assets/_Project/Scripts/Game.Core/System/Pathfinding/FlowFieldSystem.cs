using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before physics. Recomputes the shared flow field (one 8-neighbour Dijkstra
    /// search from the player cell) only when the mower moves to a new grid cell. Straight steps
    /// cost 10, diagonal steps cost 14 (в‰€в€љ2 Г— 10), so paths use diagonals where that is shorter
    /// and never cut through obstacle corners. All rocks read the same direction table, so one
    /// search serves every agent.
    /// Uses a bucketed priority queue (Dial's algorithm) instead of a binary heap: edge weights
    /// are small integers (10 and 14), so processing cells in non-decreasing distance order needs
    /// only an array of bucket heads, which is much faster than log(n) heap sift operations.
    /// Flow directions are written during relaxation (the settled cell that relaxes a neighbour
    /// becomes its first step back towards the player), so no second pass over the grid is needed.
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

        // Direction codes pointing from a relaxed neighbour back to the cell that relaxed it.
        // 0=+X, 1=-X, 2=+Z, 3=-Z, 4=+X+Z, 5=+X-Z, 6=-X+Z, 7=-X-Z.
        const byte DirPosX = 0;
        const byte DirNegX = 1;
        const byte DirPosZ = 2;
        const byte DirNegZ = 3;
        const byte DirPosXPosZ = 4;
        const byte DirPosXNegZ = 5;
        const byte DirNegXPosZ = 6;
        const byte DirNegXNegZ = 7;

        NativeArray<int> m_Distance;
        NativeArray<int> m_BucketHead;
        NativeArray<int> m_BucketNext;
        NativeArray<int> m_BucketCell;
        int m_MaxBucketUsed;
        int m_RebuildCooldown;
        int m_GridVersion;

        public void OnCreate(ref SystemState state)
        {
            m_GridVersion = int.MinValue;
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<ObstacleGridData>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<LocalTransform>();
        }

        [BurstCompile]
        public unsafe void OnUpdate(ref SystemState state)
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

            // Rebuild when the player moved to a new cell, or when ChunkStreamSystem changed the
            // window origin / blocked cells (bumped GridVersion and cleared FlowValid).
            if (grid.ValueRO.FlowValid != 0 &&
                grid.ValueRO.GridVersion == m_GridVersion &&
                math.all(grid.ValueRO.PlayerCell == playerCell))
                return;

            // Throttle while moving: skip one FixedStep between rebuilds.
            if (m_RebuildCooldown > 0)
            {
                m_RebuildCooldown--;
                return;
            }

            NativeArray<byte> blockedArray = grid.ValueRO.Blocked;
            NativeArray<byte> flowArray = grid.ValueRO.Flow;
            int width = size.x;
            int height = size.y;
            int count = width * height;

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

            int* distance = (int*)m_Distance.GetUnsafePtr();
            int* bucketHead = (int*)m_BucketHead.GetUnsafePtr();
            int* bucketNext = (int*)m_BucketNext.GetUnsafePtr();
            int* bucketCell = (int*)m_BucketCell.GetUnsafePtr();
            byte* blocked = (byte*)blockedArray.GetUnsafeReadOnlyPtr();
            byte* flow = (byte*)flowArray.GetUnsafePtr();

            // Reset the bucket heads used by previous rebuilds (m_MaxBucketUsed never shrinks,
            // so every slot that could hold a stale node id from an earlier rebuild is reset).
            for (int i = 0; i <= m_MaxBucketUsed; i++)
                bucketHead[i] = -1;
            int maxBucketUsed = 0;

            for (int i = 0; i < count; i++)
            {
                distance[i] = int.MaxValue;
                flow[i] = NoDirection;
            }

            int playerIndex = playerCell.y * width + playerCell.x;
            int pending = 0;
            int nodeCount = 0;

            distance[playerIndex] = 0;
            bucketCell[nodeCount] = playerIndex;
            bucketNext[nodeCount] = bucketHead[0];
            bucketHead[0] = nodeCount++;
            pending++;

            int currentDistance = 0;

            // Bucketed Dijkstra from the player cell. The start cell is always explored even if
            // its centre is blocked: the player's body may sit near an inflated cell centre.
            while (pending > 0)
            {
                while (currentDistance <= maxBucketUsed && bucketHead[currentDistance] < 0)
                    currentDistance++;

                if (currentDistance > maxBucketUsed)
                    break;

                int node = bucketHead[currentDistance];
                bucketHead[currentDistance] = bucketNext[node];
                pending--;

                int index = bucketCell[node];
                if (distance[index] != currentDistance)
                    continue;

                int cx = index % width;
                int cz = index / width;
                int straightDistance = currentDistance + StraightCost;
                int diagonalDistance = currentDistance + DiagonalCost;

                if (cx > 0 && cx < width - 1 && cz > 0 && cz < height - 1)
                {
                    // Interior fast path: every neighbour is in bounds, so no bounds checks.
                    RelaxStraight(index + 1, straightDistance, DirNegX, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    RelaxStraight(index - 1, straightDistance, DirPosX, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    RelaxStraight(index + width, straightDistance, DirNegZ, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    RelaxStraight(index - width, straightDistance, DirPosZ, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);

                    RelaxDiagonal(index + width + 1, index + 1, index + width, diagonalDistance, DirNegXNegZ, playerIndex, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    RelaxDiagonal(index - width + 1, index + 1, index - width, diagonalDistance, DirNegXPosZ, playerIndex, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    RelaxDiagonal(index + width - 1, index - 1, index + width, diagonalDistance, DirPosXNegZ, playerIndex, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    RelaxDiagonal(index - width - 1, index - 1, index - width, diagonalDistance, DirPosXPosZ, playerIndex, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                }
                else
                {
                    // Border cells: the cell itself is inside the grid, its neighbours may not be.
                    TryRelax(cx + 1, cz, straightDistance, DirNegX, width, height, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    TryRelax(cx - 1, cz, straightDistance, DirPosX, width, height, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    TryRelax(cx, cz + 1, straightDistance, DirNegZ, width, height, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    TryRelax(cx, cz - 1, straightDistance, DirPosZ, width, height, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);

                    TryRelaxDiagonal(cx, cz, 1, 1, diagonalDistance, DirNegXNegZ, width, height, playerIndex, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    TryRelaxDiagonal(cx, cz, 1, -1, diagonalDistance, DirNegXPosZ, width, height, playerIndex, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    TryRelaxDiagonal(cx, cz, -1, 1, diagonalDistance, DirPosXNegZ, width, height, playerIndex, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                    TryRelaxDiagonal(cx, cz, -1, -1, diagonalDistance, DirPosXPosZ, width, height, playerIndex, blocked, distance, flow, bucketHead, bucketNext, bucketCell, ref nodeCount, ref pending, ref maxBucketUsed);
                }
            }

            // Flow was written during relaxation: the neighbour that first relaxed a cell
            // (in non-decreasing distance order) is its predecessor on the shortest path.
            // The player cell keeps NoDirection.

            grid.ValueRW.PlayerCell = playerCell;
            grid.ValueRW.FlowValid = 1;
            m_GridVersion = grid.ValueRO.GridVersion;
            if (maxBucketUsed > m_MaxBucketUsed)
                m_MaxBucketUsed = maxBucketUsed;
            m_RebuildCooldown = 1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe void RelaxStraight(
            int neighbour, int newDistance, byte direction,
            byte* blocked, int* distance, byte* flow,
            int* bucketHead, int* bucketNext, int* bucketCell,
            ref int nodeCount, ref int pending, ref int maxBucketUsed)
        {
            if (blocked[neighbour] != 0 || newDistance >= distance[neighbour])
                return;

            distance[neighbour] = newDistance;
            flow[neighbour] = direction;
            int node = nodeCount++;
            bucketCell[node] = neighbour;
            bucketNext[node] = bucketHead[newDistance];
            bucketHead[newDistance] = node;
            if (newDistance > maxBucketUsed)
                maxBucketUsed = newDistance;
            pending++;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe void RelaxDiagonal(
            int neighbour, int sideA, int sideB, int newDistance, byte direction, int playerIndex,
            byte* blocked, int* distance, byte* flow,
            int* bucketHead, int* bucketNext, int* bucketCell,
            ref int nodeCount, ref int pending, ref int maxBucketUsed)
        {
            if (blocked[neighbour] != 0)
                return;

            // No corner cutting: both side cells around the shared corner must be free.
            if ((sideA != playerIndex && blocked[sideA] != 0) ||
                (sideB != playerIndex && blocked[sideB] != 0))
                return;

            if (newDistance >= distance[neighbour])
                return;

            distance[neighbour] = newDistance;
            flow[neighbour] = direction;
            int node = nodeCount++;
            bucketCell[node] = neighbour;
            bucketNext[node] = bucketHead[newDistance];
            bucketHead[newDistance] = node;
            if (newDistance > maxBucketUsed)
                maxBucketUsed = newDistance;
            pending++;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe void TryRelax(
            int nx, int nz, int newDistance, byte direction,
            int width, int height,
            byte* blocked, int* distance, byte* flow,
            int* bucketHead, int* bucketNext, int* bucketCell,
            ref int nodeCount, ref int pending, ref int maxBucketUsed)
        {
            if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                return;

            RelaxStraight(nz * width + nx, newDistance, direction,
                blocked, distance, flow, bucketHead, bucketNext, bucketCell,
                ref nodeCount, ref pending, ref maxBucketUsed);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe void TryRelaxDiagonal(
            int x, int z, int dx, int dz, int newDistance, byte direction,
            int width, int height, int playerIndex,
            byte* blocked, int* distance, byte* flow,
            int* bucketHead, int* bucketNext, int* bucketCell,
            ref int nodeCount, ref int pending, ref int maxBucketUsed)
        {
            int nx = x + dx;
            int nz = z + dz;
            if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                return;

            int neighbour = nz * width + nx;
            if (blocked[neighbour] != 0)
                return;

            int sideAX = x + dx;
            int sideAZ = z;
            if (sideAX < 0 || sideAZ < 0 || sideAX >= width || sideAZ >= height)
                return;
            int sideA = sideAZ * width + sideAX;
            if (sideA != playerIndex && blocked[sideA] != 0)
                return;

            int sideBX = x;
            int sideBZ = z + dz;
            if (sideBX < 0 || sideBZ < 0 || sideBX >= width || sideBZ >= height)
                return;
            int sideB = sideBZ * width + sideBX;
            if (sideB != playerIndex && blocked[sideB] != 0)
                return;

            if (newDistance >= distance[neighbour])
                return;

            distance[neighbour] = newDistance;
            flow[neighbour] = direction;
            int node = nodeCount++;
            bucketCell[node] = neighbour;
            bucketNext[node] = bucketHead[newDistance];
            bucketHead[newDistance] = node;
            if (newDistance > maxBucketUsed)
                maxBucketUsed = newDistance;
            pending++;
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
