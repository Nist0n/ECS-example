using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Init, once, after <see cref="ObstacleSpawnSystem"/>. Builds the static pathfinding grid
    /// covering the whole field: marks obstacle cells inflated by the rock radius and the field
    /// border as blocked. The flow itself is computed later by <c>FlowFieldSystem</c> whenever the
    /// player changes cell.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateAfter(typeof(ObstacleSpawnSystem))]
    public partial struct ObstacleGridBuildSystem : ISystem
    {
        NativeArray<byte> m_Blocked;
        NativeArray<byte> m_Flow;
        int m_LastGeneration;

        public void OnCreate(ref SystemState state)
        {
            m_LastGeneration = int.MinValue;
        }

        public void OnUpdate(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingleton<RunState>(out RunState runState) ||
                runState.Phase != RunPhase.Playing)
                return;

            // Rebuild once per run generation. The native arrays are owned by this system and
            // are reused across resets; only the singleton data/flow is recomputed.
            if (runState.Generation == m_LastGeneration)
                return;

            int cellsPerAxis = math.max(1, (int)math.round(2f * FieldSettings.HalfExtent / FieldSettings.CellSize));
            var size = new int2(cellsPerAxis, cellsPerAxis);
            int count = cellsPerAxis * cellsPerAxis;
            float cell = FieldSettings.CellSize;
            var origin = new float2(-FieldSettings.HalfExtent, -FieldSettings.HalfExtent);

            if (!m_Blocked.IsCreated || m_Blocked.Length != count)
            {
                if (m_Blocked.IsCreated) m_Blocked.Dispose();
                if (m_Flow.IsCreated) m_Flow.Dispose();
                m_Blocked = new NativeArray<byte>(count, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                m_Flow = new NativeArray<byte>(count, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            }
            else
            {
                // A new run may have a different obstacle layout: clear the previous blocked map.
                for (int i = 0; i < count; i++)
                    m_Blocked[i] = 0;
            }

            // Field border is impassable so the flow field never routes rocks off the ground.
            for (int z = 0; z < size.y; z++)
            for (int x = 0; x < size.x; x++)
            {
                if (x == 0 || z == 0 || x == size.x - 1 || z == size.y - 1)
                    m_Blocked[z * size.x + x] = 1;
            }

            // Block every cell whose centre is inside an obstacle box inflated by the rock radius.
            var query = state.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<GridObstacle>(),
                ComponentType.ReadOnly<LocalTransform>());

            using var transforms = query.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            using var obstacles = query.ToComponentDataArray<GridObstacle>(Allocator.Temp);
            query.Dispose();

            float clearance = FieldSettings.RockRadius;

            for (int i = 0; i < transforms.Length; i++)
            {
                float3 center = transforms[i].Position;
                float half = obstacles[i].HalfExtent + clearance;

                int minX = (int)math.floor((center.x - half - origin.x) / cell);
                int maxX = (int)math.floor((center.x + half - origin.x) / cell);
                int minZ = (int)math.floor((center.z - half - origin.y) / cell);
                int maxZ = (int)math.floor((center.z + half - origin.y) / cell);

                minX = math.max(0, minX);
                minZ = math.max(0, minZ);
                maxX = math.min(size.x - 1, maxX);
                maxZ = math.min(size.y - 1, maxZ);

                for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                {
                    var cellCenter = origin + (new float2(x, z) + 0.5f) * cell;
                    if (math.abs(cellCenter.x - center.x) <= half &&
                        math.abs(cellCenter.y - center.z) <= half)
                    {
                        m_Blocked[z * size.x + x] = 1;
                    }
                }
            }

            for (int i = 0; i < count; i++)
                m_Flow[i] = 255;

            var gridData = new ObstacleGridData
            {
                Size = size,
                CellSize = cell,
                Origin = origin,
                Blocked = m_Blocked,
                Flow = m_Flow,
                PlayerCell = new int2(-9999, -9999),
                FlowValid = 0
            };

            if (SystemAPI.TryGetSingletonEntity<ObstacleGridData>(out Entity gridEntity))
            {
                state.EntityManager.SetComponentData(gridEntity, gridData);
            }
            else
            {
                gridEntity = state.EntityManager.CreateEntity();
                state.EntityManager.AddComponentData(gridEntity, gridData);
            }

            m_LastGeneration = runState.Generation;
        }

        public void OnDestroy(ref SystemState state)
        {
            if (m_Blocked.IsCreated) m_Blocked.Dispose();
            if (m_Flow.IsCreated) m_Flow.Dispose();
        }
    }
}
