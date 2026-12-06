using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Init, once, after <see cref="ObstacleSpawnSystem"/>. Builds the static pathfinding grid
    /// (<see cref="ObstacleGridData"/>) covering the whole field: marks obstacle cells inflated by
    /// the rock radius and the field border as blocked. The BFS flow itself is computed later by
    /// <c>FlowFieldSystem</c> whenever the player changes cell. AGENTS.md §4.1 / §6.5.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateAfter(typeof(ObstacleSpawnSystem))]
    public partial struct ObstacleGridBuildSystem : ISystem
    {
        NativeArray<byte> m_Blocked;
        NativeArray<byte> m_Flow;
        NativeArray<ushort> m_Dist;
        NativeArray<int> m_Queue;
        bool m_Built;

        public void OnUpdate(ref SystemState state)
        {
            if (m_Built)
                return;
            m_Built = true;

            int cellsPerAxis = math.max(1, (int)math.round(2f * FieldSettings.HalfExtent / FieldSettings.CellSize));
            var size = new int2(cellsPerAxis, cellsPerAxis);
            int count = cellsPerAxis * cellsPerAxis;
            float cell = FieldSettings.CellSize;
            var origin = new float2(-FieldSettings.HalfExtent, -FieldSettings.HalfExtent);

            m_Blocked = new NativeArray<byte>(count, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            m_Flow = new NativeArray<byte>(count, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            m_Dist = new NativeArray<ushort>(count, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            m_Queue = new NativeArray<int>(count, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            // Field border is impassable so the flow field never routes rocks off the ground.
            for (int z = 0; z < size.y; z++)
            for (int x = 0; x < size.x; x++)
            {
                if (x == 0 || z == 0 || x == size.x - 1 || z == size.y - 1)
                    m_Blocked[z * size.x + x] = 1;
            }

            // Block every cell whose centre lies within (obstacle radius + rock radius) of an obstacle.
            var query = state.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<GridObstacle>(),
                ComponentType.ReadOnly<LocalTransform>());

            using var transforms = query.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            using var obstacles = query.ToComponentDataArray<GridObstacle>(Allocator.Temp);
            query.Dispose();

            // Match the physical box colliders exactly: the rock is a circle of FieldSettings.RockRadius,
            // so the real keep-out shape is the box grown by that radius with rounded corners (Minkowski
            // sum). Treating it as a square over-blocks and can close a corridor that the rock can
            // physically drive through, which is what made rocks jam between two obstacles.
            // The margin is small (0.05 m): a gap only slightly wider than the rock must still be
            // routed through rather than always sent around, and the rock's low-friction material
            // plus the tangential nudge in RockMoveSystem keep it moving once it is inside the gap.
            const float GapMargin = 0.05f;
            float clearance = FieldSettings.RockRadius + GapMargin;
            float clearanceSq = clearance * clearance;

            for (int i = 0; i < transforms.Length; i++)
            {
                float3 center = transforms[i].Position;
                float half = obstacles[i].Radius;
                float2 centerXZ = center.xz;
                float expand = half + clearance;

                int minX = (int)math.floor((center.x - expand - origin.x) / cell);
                int maxX = (int)math.ceil((center.x + expand - origin.x) / cell);
                int minZ = (int)math.floor((center.z - expand - origin.y) / cell);
                int maxZ = (int)math.ceil((center.z + expand - origin.y) / cell);

                minX = math.max(0, minX);
                minZ = math.max(0, minZ);
                maxX = math.min(size.x - 1, maxX);
                maxZ = math.min(size.y - 1, maxZ);

                for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                {
                    var cellCenter = origin + (new float2(x, z) + 0.5f) * cell;

                    // Distance from the cell centre to the box: clamp into the box, measure the rest.
                    float2 offset = math.abs(cellCenter - centerXZ) - new float2(half, half);
                    offset = math.max(offset, float2.zero);

                    if (math.lengthsq(offset) <= clearanceSq)
                        m_Blocked[z * size.x + x] = 1;
                }
            }

            for (int i = 0; i < count; i++)
                m_Flow[i] = 255;

            var gridEntity = state.EntityManager.CreateEntity();
            state.EntityManager.AddComponentData(gridEntity, new ObstacleGridData
            {
                Size = size,
                CellSize = cell,
                Origin = origin,
                Blocked = m_Blocked,
                Flow = m_Flow,
                Dist = m_Dist,
                Queue = m_Queue,
                ComputedPlayerCell = new int2(-9999, -9999),
                HasFlow = 0
            });
        }

        public void OnDestroy(ref SystemState state)
        {
            if (m_Blocked.IsCreated) m_Blocked.Dispose();
            if (m_Flow.IsCreated) m_Flow.Dispose();
            if (m_Dist.IsCreated) m_Dist.Dispose();
            if (m_Queue.IsCreated) m_Queue.Dispose();
        }
    }
}
