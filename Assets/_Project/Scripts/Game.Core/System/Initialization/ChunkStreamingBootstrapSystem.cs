using Game.Core.Components;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Unity.Scenes;

namespace Game.Core.Systems
{
    /// <summary>
    /// Initialization, after the mower exists. One-time setup for the infinite chunked world:
    /// ensures the <see cref="ChunkStreamingSettings"/> singleton exists (with runtime defaults when
    /// no <c>ChunkStreamingAuthoring</c> is baked) and creates the fixed-size windowed pathfinding
    /// grid (<see cref="ObstacleGridData"/>) that <c>ChunkStreamSystem</c> then fills in as chunks
    /// load and unload. Owns and disposes the native grid arrays. Disables itself once the grid and
    /// settings exist, so it does no per-frame work afterwards.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateAfter(typeof(MowerSpawnSystem))]
    public partial struct ChunkStreamingBootstrapSystem : ISystem
    {
        EntityQuery m_GridQuery;
        EntityQuery m_SettingsQuery;
        EntityQuery m_SceneQuery;

        public void OnCreate(ref SystemState state)
        {
            m_GridQuery = state.GetEntityQuery(ComponentType.ReadOnly<ObstacleGridData>());
            m_SettingsQuery = state.GetEntityQuery(ComponentType.ReadOnly<ChunkStreamingSettings>());
            m_SceneQuery = state.GetEntityQuery(ComponentType.ReadOnly<SceneReference>());
        }

        public void OnUpdate(ref SystemState state)
        {
            // ChunkStreamingSettings may be baked by ChunkStreamingAuthoring in a SubScene. SubScene
            // streaming is asynchronous, so on the first frames the baked singleton is simply not in
            // the world yet (and in StartMenu no SubScene is registered at all). Waiting until
            // streaming finishes prevents creating a fallback that would duplicate the baked
            // singleton ("GetSingleton() ... but there are 2").
            if (SubSceneStreaming.IsStreamingPending(state.WorldUnmanaged, m_SceneQuery))
                return;

            var em = state.EntityManager;

            // The grid singleton is runtime-only (never baked), so it can be created immediately.
            if (m_GridQuery.CalculateEntityCount() == 0)
                CreateGrid(em);

            if (m_SettingsQuery.CalculateEntityCount() != 0)
            {
                state.Enabled = false;
                return;
            }

            var settingsEntity = em.CreateEntity();
            em.AddComponentData(settingsEntity, new ChunkStreamingSettings
            {
                GroundPrefab = Entity.Null,
                GrassPerChunk = 4000,
                ObstaclesPerChunk = 2,
                ObstacleHalfExtent = 0.75f
            });
            em.AddBuffer<ChunkObstaclePrefab>(settingsEntity);
            Debug.LogWarning(
                "ChunkStreamingBootstrapSystem: no ChunkStreamingSettings baked (add ChunkStreamingAuthoring to the Field subscene). " +
                "Using defaults: procedural cube obstacles, no ground prefab, no obstacle prefabs.");
            state.Enabled = false;
        }

        static void CreateGrid(EntityManager em)
        {
            int cellCount = FieldSettings.WindowCellCount;
            var blocked = new NativeArray<byte>(cellCount, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var flow = new NativeArray<byte>(cellCount, Allocator.Persistent);
            for (int i = 0; i < flow.Length; i++)
                flow[i] = 255;

            int chunkCount = FieldSettings.WindowChunksPerAxis * FieldSettings.WindowChunksPerAxis;
            var chunkLoaded = new NativeArray<byte>(chunkCount, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            var gridEntity = em.CreateEntity();
            em.AddComponentData(gridEntity, new ObstacleGridData
            {
                Size = new int2(FieldSettings.WindowCellsPerAxis, FieldSettings.WindowCellsPerAxis),
                CellSize = FieldSettings.CellSize,
                Origin = float2.zero,
                Blocked = blocked,
                Flow = flow,
                ChunkLoaded = chunkLoaded,
                WindowMinChunk = new int2(int.MinValue, int.MinValue),
                GridVersion = 0,
                PlayerCell = default,
                FlowValid = 0
            });
        }

        public void OnDestroy(ref SystemState state)
        {
            var em = state.EntityManager;
            if (m_GridQuery.CalculateEntityCount() != 1)
                return;

            var grid = m_GridQuery.GetSingleton<ObstacleGridData>();
            if (grid.Blocked.IsCreated) grid.Blocked.Dispose();
            if (grid.Flow.IsCreated) grid.Flow.Dispose();
            if (grid.ChunkLoaded.IsCreated) grid.ChunkLoaded.Dispose();
        }
    }
}
