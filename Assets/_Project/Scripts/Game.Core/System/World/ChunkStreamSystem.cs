using System;
using System.Collections.Generic;
using Game.Core.Components;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using Random = Unity.Mathematics.Random;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before rocks/pathfinding/physics. Owns the infinite chunked world:
    /// a 5x5 chunk window (100x100 m) around the player's chunk is kept loaded.
    /// <list type="bullet">
    /// <item>Loading a chunk spawns the ground prefab, deterministically generates its obstacles
    /// (per-chunk RNG seeded from RunState.Seed + chunk coordinate, so a revisited chunk is identical),
    /// writes the obstacles into the windowed pathfinding grid and queues its grass.</item>
    /// <item>Grass is filled progressively from GrassSpawner.SpawnPerStep, nearest chunks first, and
    /// capped by GrassSpawner.MaxAlive. Unloaded grass is simply gone; returning to a chunk regrows
    /// the same tufts (the field is an infinite resource).</item>
    /// <item>Unloading a chunk clears its grid cells and ChunkLoaded bit, destroys its ground and
    /// obstacles immediately and drains its grass entities across several steps (budget per step)
    /// so crossing a chunk border never destroys tens of thousands of entities in one frame.</item>
    /// <item>Rocks are owned by RockLifecycleSystem; it treats rocks whose chunk is no longer loaded
    /// as retired and respawns them gradually through the normal pending queue.</item>
    /// </list>
    /// Window shifts, chunk loads/unloads and obstacle changes bump ObstacleGridData.GridVersion
    /// and clear FlowValid, which makes FlowFieldSystem rebuild over the current window.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(RockContactSystem))]
    [UpdateBefore(typeof(FlowFieldSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial class ChunkStreamSystem : SystemBase
    {
        const int LoadChunksPerStep = 2;
        const int UnloadEntitiesPerStep = 2500;
        const int MaxGrassAttemptsPerTuft = 8;
        const int MaxObstaclePlacementAttempts = 32;
        const float ObstacleEdgeMargin = 1.5f;
        const float ObstacleGap = 2f;
        const float SpawnClearance = 10f;
        const uint ObstacleSalt = 0x9E3779B9u;
        const uint GrassSalt = 0x85EBCA6Bu;

        // Grass only exists around the perspective camera footprint (plus hysteresis margins).
        // Chunks are activated when they overlap the visible trapezoid grown by ActivateMargin
        // and released once they are outside it grown by ReleaseMargin, so walking around the
        // world does not thrash grass on/off across a chunk border.
        const float GrassActivateMargin = 3f;
        const float GrassReleaseMargin = 12f;

        sealed class ChunkState
        {
            public int2 Coord;
            public Entity Ground;
            public readonly List<ObstacleInfo> Obstacles = new List<ObstacleInfo>();
            public readonly List<Entity> GrassEntities = new List<Entity>();
            public int GrassSpawned;
            public int GrassTarget;
            public uint GrassSeed;
            public Random GrassRng;
            public bool GrassActive;
            public bool GrassDraining;
            public int DrainIndex;
        }

        struct ObstacleInfo
        {
            public float2 Position;
            public float Half;
        }

        struct GrassPoint
        {
            public float2 Position;
            public quaternion Rotation;
            public float Scale;
            public float Speed;
        }

        struct ChunkCandidate
        {
            public int2 Coord;
            public int DistanceSq;
        }

        const int WindowChunkCapacity = FieldSettings.WindowChunksPerAxis * FieldSettings.WindowChunksPerAxis;

        readonly Dictionary<int2, ChunkState> m_Loaded = new Dictionary<int2, ChunkState>(WindowChunkCapacity);
        readonly List<ChunkState> m_Unloading = new List<ChunkState>();
        readonly HashSet<int2> m_UnloadingCoords = new HashSet<int2>(WindowChunkCapacity);
        readonly List<ChunkState> m_GrassOrder = new List<ChunkState>(WindowChunkCapacity);
        readonly List<ChunkCandidate> m_Candidates = new List<ChunkCandidate>(WindowChunkCapacity);
        readonly List<int2> m_LoadedKeys = new List<int2>(WindowChunkCapacity);
        readonly List<Entity> m_ObstaclePrefabs = new List<Entity>(4);
        // ChunkState objects and their inner lists are reused across chunk loads/unloads.
        readonly Stack<ChunkState> m_StatePool = new Stack<ChunkState>(WindowChunkCapacity);
        // Reused scratch buffer for grass placement points (grown on demand).
        NativeArray<GrassPoint> m_GrassPoints;

        int2 m_GrassOrderPlayerChunk;

        BlobAssetReference<Unity.Physics.Collider> m_CubeObstacleCollider;
        RenderMeshArray m_CubeRenderMeshArray;
        RenderMeshDescription m_CubeRenderDescription;
        bool m_CubeRenderDataReady;

        EntityQuery m_PlayerQuery;
        EntityQuery m_GrassQuery;
        EntityQuery m_SettingsQuery;

        int m_Generation = int.MinValue;
        bool m_GrassPrefabPrepared;
        bool m_WarnedNoGrassPrefab;
        bool m_WarnedNoGroundPrefab;
        ComponentType m_EditorRenderDataType;
        bool m_HasEditorRenderDataType;

        protected override void OnCreate()
        {
            RequireForUpdate<RunState>();
            RequireForUpdate<ChunkStreamingSettings>();
            RequireForUpdate<ObstacleGridData>();
            RequireForUpdate<PlayerTag>();

            m_PlayerQuery = GetEntityQuery(ComponentType.ReadOnly<PlayerTag>());
            m_GrassQuery = GetEntityQuery(ComponentType.ReadOnly<Grass>());
            m_SettingsQuery = GetEntityQuery(ComponentType.ReadOnly<ChunkStreamingSettings>());
            m_GrassPoints = new NativeArray<GrassPoint>(16, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);

            // Grass prefabs baked from a subscene carry the editor-only scene culling mask, which
            // makes runtime instances render in the Scene view but get culled by the Game camera.
            m_HasEditorRenderDataType = TryFindEditorRenderDataType(out Type editorRenderDataType);
            if (m_HasEditorRenderDataType)
                m_EditorRenderDataType = new ComponentType(editorRenderDataType);
        }

        static bool TryFindEditorRenderDataType(out Type type)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType("Unity.Entities.EditorRenderData");
                if (type != null)
                    return true;
            }

            type = null;
            return false;
        }

        protected override void OnUpdate()
        {
            var em = EntityManager;

            Entity runStateEntity = SystemAPI.GetSingletonEntity<RunState>();
            RunState runState = em.GetComponentData<RunState>(runStateEntity);

            // A new generation means GameFlowSystem reset the run and destroyed every RunScoped
            // entity (including chunk grounds, obstacles and grass): drop all chunk bookkeeping.
            if (runState.Generation != m_Generation)
            {
                m_Generation = runState.Generation;
                ResetTracking(em);
            }

            if (runState.Phase != RunPhase.Playing)
                return;

            // Defensive: a runtime fallback plus a baked authoring would create two singletons.
            if (m_SettingsQuery.CalculateEntityCount() != 1)
                return;

            Entity settingsEntity = m_SettingsQuery.GetSingletonEntity();
            ChunkStreamingSettings settings = em.GetComponentData<ChunkStreamingSettings>(settingsEntity);

            // Copy the prefab list before any structural change invalidates the buffer.
            m_ObstaclePrefabs.Clear();
            if (em.HasBuffer<ChunkObstaclePrefab>(settingsEntity))
            {
                var prefabBuffer = em.GetBuffer<ChunkObstaclePrefab>(settingsEntity);
                for (int i = 0; i < prefabBuffer.Length; i++)
                {
                    Entity prefab = prefabBuffer[i].Prefab;
                    if (prefab != Entity.Null)
                        m_ObstaclePrefabs.Add(prefab);
                }
            }

            Entity gridEntity = SystemAPI.GetSingletonEntity<ObstacleGridData>();
            ObstacleGridData grid = em.GetComponentData<ObstacleGridData>(gridEntity);

            bool hasMowerSpawner = SystemAPI.TryGetSingleton<MowerSpawner>(out MowerSpawner mowerSpawner);
            float2 spawnPoint = hasMowerSpawner ? mowerSpawner.SpawnPosition.xz : float2.zero;

            bool hasGrassSpawner = SystemAPI.TryGetSingleton<GrassSpawner>(out GrassSpawner grassSpawner);

            Entity playerEntity = m_PlayerQuery.GetSingletonEntity();
            float2 playerXZ = em.GetComponentData<LocalTransform>(playerEntity).Position.xz;
            int2 playerChunk = ChunkMath.ChunkOf(playerXZ);

            // 1) Anchor the grid window at the player's chunk. Re-applies obstacles of every chunk
            //    that stays loaded so their cells land at the new grid coordinates.
            int2 windowMin = ChunkMath.WindowMinChunk(playerChunk);
            if (grid.WindowMinChunk.x != windowMin.x || grid.WindowMinChunk.y != windowMin.y)
                ShiftWindow(ref grid, windowMin);

            // 2) Start unloading chunks that fell out of the load radius.
            m_LoadedKeys.Clear();
            foreach (var pair in m_Loaded)
                m_LoadedKeys.Add(pair.Key);
            for (int i = 0; i < m_LoadedKeys.Count; i++)
            {
                int2 coord = m_LoadedKeys[i];
                if (!ChunkMath.IsWithinLoadRadius(coord, playerChunk))
                    StartUnload(coord, ref grid, em);
            }

            // 3) Load missing chunks, nearest first, with a per-step budget.
            m_Candidates.Clear();
            for (int dz = -FieldSettings.ChunkLoadRadius; dz <= FieldSettings.ChunkLoadRadius; dz++)
            for (int dx = -FieldSettings.ChunkLoadRadius; dx <= FieldSettings.ChunkLoadRadius; dx++)
            {
                int2 coord = playerChunk + new int2(dx, dz);
                if (m_Loaded.ContainsKey(coord) || m_UnloadingCoords.Contains(coord))
                    continue;

                m_Candidates.Add(new ChunkCandidate { Coord = coord, DistanceSq = dx * dx + dz * dz });
            }

            if (m_Candidates.Count > 0)
            {
                SortCandidates();
                int toLoad = math.min(LoadChunksPerStep, m_Candidates.Count);
                for (int i = 0; i < toLoad; i++)
                {
                    LoadChunk(
                        m_Candidates[i].Coord,
                        ref grid,
                        em,
                        in settings,
                        in grassSpawner,
                        hasGrassSpawner,
                        runState.Seed,
                        spawnPoint);
                }
            }

            // 4) Grass lives only around the visible camera footprint. Release chunks that
            //    drifted out of view (freeing the global grass cap for newly visible chunks)
            //    and activate chunks that entered view.
            CameraViewState view = SystemAPI.TryGetSingleton<CameraViewState>(out CameraViewState cameraView)
                ? cameraView
                : default;
            UpdateGrassActivity(in view);

            // 5) Drain grass of unloading chunks and released chunks without a one-frame spike.
            DrainGrass(em);

            // 6) Fill active chunks evenly across the whole visible area instead of saturating
            //    the nearest chunk first.
            if (hasGrassSpawner && grassSpawner.Prefab != Entity.Null)
                FillGrass(ref grid, em, in grassSpawner, playerChunk, playerXZ);

            em.SetComponentData(gridEntity, grid);
        }

        static int CompareCandidates(ChunkCandidate a, ChunkCandidate b) => a.DistanceSq.CompareTo(b.DistanceSq);

        // ---------------------------------------------------------------------------------------------
        // Reset / window / grid bookkeeping
        // ---------------------------------------------------------------------------------------------

        void ResetTracking(EntityManager em)
        {
            foreach (var pair in m_Loaded)
                ReleaseState(pair.Value);
            for (int i = 0; i < m_Unloading.Count; i++)
                ReleaseState(m_Unloading[i]);
            m_Loaded.Clear();
            m_Unloading.Clear();
            m_UnloadingCoords.Clear();

            Entity gridEntity = SystemAPI.GetSingletonEntity<ObstacleGridData>();
            ObstacleGridData grid = em.GetComponentData<ObstacleGridData>(gridEntity);

            for (int i = 0; i < grid.Blocked.Length; i++)
                grid.Blocked[i] = 0;
            for (int i = 0; i < grid.Flow.Length; i++)
                grid.Flow[i] = 255;
            for (int i = 0; i < grid.ChunkLoaded.Length; i++)
                grid.ChunkLoaded[i] = 0;

            grid.WindowMinChunk = new int2(int.MinValue, int.MinValue);
            grid.Origin = float2.zero;
            grid.GridVersion++;
            grid.FlowValid = 0;

            em.SetComponentData(gridEntity, grid);
        }

        void ShiftWindow(ref ObstacleGridData grid, int2 windowMin)
        {
            grid.WindowMinChunk = windowMin;
            grid.Origin = (float2)windowMin * FieldSettings.ChunkSize;

            for (int i = 0; i < grid.Blocked.Length; i++)
            {
                grid.Blocked[i] = 0;
                grid.Flow[i] = 255;
            }
            for (int i = 0; i < grid.ChunkLoaded.Length; i++)
                grid.ChunkLoaded[i] = 0;

            foreach (var pair in m_Loaded)
            {
                ChunkState state = pair.Value;
                if (ChunkMath.IsInsideWindow(state.Coord, windowMin))
                    ApplyChunkToGrid(ref grid, state);
            }

            grid.GridVersion++;
            grid.FlowValid = 0;
        }

        void ApplyChunkToGrid(ref ObstacleGridData grid, ChunkState state)
        {
            if (!ChunkMath.IsInsideWindow(state.Coord, grid.WindowMinChunk))
                return;

            int relX = state.Coord.x - grid.WindowMinChunk.x;
            int relY = state.Coord.y - grid.WindowMinChunk.y;
            grid.ChunkLoaded[relY * FieldSettings.WindowChunksPerAxis + relX] = 1;

            float cellSize = grid.CellSize;
            int2 size = grid.Size;
            float clearance = FieldSettings.RockRadius;

            for (int o = 0; o < state.Obstacles.Count; o++)
            {
                ObstacleInfo obstacle = state.Obstacles[o];
                float half = obstacle.Half + clearance;

                int x0 = (int)math.floor((obstacle.Position.x - half - grid.Origin.x) / cellSize);
                int x1 = (int)math.floor((obstacle.Position.x + half - grid.Origin.x) / cellSize);
                int z0 = (int)math.floor((obstacle.Position.y - half - grid.Origin.y) / cellSize);
                int z1 = (int)math.floor((obstacle.Position.y + half - grid.Origin.y) / cellSize);

                x0 = math.max(x0, 0);
                z0 = math.max(z0, 0);
                x1 = math.min(x1, size.x - 1);
                z1 = math.min(z1, size.y - 1);

                for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float2 cellCenter = grid.Origin + (new float2(x, z) + 0.5f) * cellSize;
                    if (math.abs(cellCenter.x - obstacle.Position.x) <= half &&
                        math.abs(cellCenter.y - obstacle.Position.y) <= half)
                        grid.Blocked[z * size.x + x] = 1;
                }
            }
        }

        void ClearChunkCells(ref ObstacleGridData grid, int2 coord)
        {
            if (!ChunkMath.IsInsideWindow(coord, grid.WindowMinChunk))
                return;

            int relX = coord.x - grid.WindowMinChunk.x;
            int relY = coord.y - grid.WindowMinChunk.y;
            grid.ChunkLoaded[relY * FieldSettings.WindowChunksPerAxis + relX] = 0;

            int cellsPerChunk = FieldSettings.CellsPerChunkAxis;
            int cx0 = relX * cellsPerChunk;
            int cz0 = relY * cellsPerChunk;
            int windowSize = FieldSettings.WindowCellsPerAxis;

            for (int z = cz0; z < cz0 + cellsPerChunk; z++)
            for (int x = cx0; x < cx0 + cellsPerChunk; x++)
            {
                int index = z * windowSize + x;
                grid.Blocked[index] = 0;
                grid.Flow[index] = 255;
            }
        }

        ChunkState AcquireState()
        {
            if (m_StatePool.Count == 0)
                return new ChunkState();

            ChunkState state = m_StatePool.Pop();
            state.Obstacles.Clear();
            state.GrassEntities.Clear();
            return state;
        }

        void ReleaseState(ChunkState state)
        {
            state.Ground = Entity.Null;
            state.GrassSpawned = 0;
            state.GrassTarget = 0;
            state.GrassActive = false;
            state.GrassDraining = false;
            state.DrainIndex = 0;
            state.Obstacles.Clear();
            state.GrassEntities.Clear();
            m_StatePool.Push(state);
        }

        // ---------------------------------------------------------------------------------------------
        // Loading / unloading chunks
        // ---------------------------------------------------------------------------------------------

        void LoadChunk(
            int2 coord,
            ref ObstacleGridData grid,
            EntityManager em,
            in ChunkStreamingSettings settings,
            in GrassSpawner grassSpawner,
            bool hasGrassSpawner,
            uint runSeed,
            float2 spawnPoint)
        {
            float chunkSize = FieldSettings.ChunkSize;
            float2 origin = ChunkMath.ChunkOrigin(coord);
            float2 center = origin + new float2(chunkSize * 0.5f);

            uint grassSeed = ChunkMath.SeedFor(runSeed, coord, GrassSalt);
            ChunkState state = AcquireState();
            state.Coord = coord;
            state.Ground = Entity.Null;
            state.Obstacles.Clear();
            state.GrassEntities.Clear();
            state.GrassSpawned = 0;
            state.GrassTarget = hasGrassSpawner ? math.max(0, settings.GrassPerChunk) : 0;
            state.GrassSeed = grassSeed;
            state.GrassRng = new Random(grassSeed);
            // Pre-size the per-chunk lists once so spawning never grows them mid-play (no GC).
            int obstacleCapacity = math.max(0, settings.ObstaclesPerChunk);
            if (state.Obstacles.Capacity < obstacleCapacity)
                state.Obstacles.Capacity = obstacleCapacity;
            if (state.GrassEntities.Capacity < state.GrassTarget)
                state.GrassEntities.Capacity = state.GrassTarget;
            state.GrassActive = false;
            state.GrassDraining = false;
            state.DrainIndex = 0;

            // Ground tile (user prefab; optional).
            if (settings.GroundPrefab != Entity.Null)
            {
                Entity ground = em.Instantiate(settings.GroundPrefab);
                if (em.HasComponent<LocalTransform>(ground))
                {
                    var transform = em.GetComponentData<LocalTransform>(ground);
                    transform.Position = new float3(center.x, transform.Position.y, center.y);
                    em.SetComponentData(ground, transform);
                }

                AddOwnerComponents(em, ground, coord);
                state.Ground = ground;
            }
            else if (!m_WarnedNoGroundPrefab)
            {
                m_WarnedNoGroundPrefab = true;
                Debug.LogWarning(
                    "ChunkStreamSystem: ChunkStreamingSettings has no ground prefab; chunks will have no ground visuals. " +
                    "Assign one in ChunkStreamingAuthoring (Field subscene).");
            }

            // Obstacles: deterministic per chunk from RunState.Seed + chunk coordinate.
            var obstacleRng = new Random(ChunkMath.SeedFor(runSeed, coord, ObstacleSalt));
            int obstacleCount = math.max(0, settings.ObstaclesPerChunk);
            float prefabHalf = math.max(0.05f, settings.ObstacleHalfExtent);

            for (int i = 0; i < obstacleCount; i++)
            {
                bool placed = false;
                float2 position = default;
                float half = 0f;
                float cubeSize = 0f;
                int prefabIndex = -1;

                for (int attempt = 0; attempt < MaxObstaclePlacementAttempts && !placed; attempt++)
                {
                    prefabIndex = m_ObstaclePrefabs.Count > 0
                        ? obstacleRng.NextInt(0, m_ObstaclePrefabs.Count)
                        : -1;

                    if (prefabIndex >= 0)
                    {
                        half = prefabHalf;
                    }
                    else
                    {
                        cubeSize = obstacleRng.NextFloat(1.5f, 2.6f);
                        half = cubeSize * 0.5f;
                    }

                    float margin = half + ObstacleEdgeMargin;
                    if (chunkSize - margin <= margin)
                        continue;

                    position = origin + new float2(
                        obstacleRng.NextFloat(margin, chunkSize - margin),
                        obstacleRng.NextFloat(margin, chunkSize - margin));

                    // Keep the mower spawn area free.
                    if (math.distance(position, spawnPoint) < SpawnClearance + half)
                        continue;

                    bool overlaps = false;
                    for (int k = 0; k < state.Obstacles.Count; k++)
                    {
                        float minDistance = half + state.Obstacles[k].Half + ObstacleGap;
                        if (math.distancesq(position, state.Obstacles[k].Position) < minDistance * minDistance)
                        {
                            overlaps = true;
                            break;
                        }
                    }

                    if (!overlaps)
                        placed = true;
                }

                if (!placed)
                    continue;

                if (prefabIndex >= 0)
                {
                    Entity prefab = m_ObstaclePrefabs[prefabIndex];
                    Entity obstacle = em.Instantiate(prefab);
                    if (em.HasComponent<LocalTransform>(obstacle))
                    {
                        var transform = em.GetComponentData<LocalTransform>(obstacle);
                        quaternion yaw = quaternion.RotateY(obstacleRng.NextFloat(0f, math.PI * 2f));
                        transform.Position = new float3(position.x, transform.Position.y, position.y);
                        transform.Rotation = math.mul(yaw, transform.Rotation);
                        em.SetComponentData(obstacle, transform);
                    }

                    AddOwnerComponents(em, obstacle, coord);
                    if (!em.HasComponent<GridObstacle>(obstacle))
                        em.AddComponentData(obstacle, new GridObstacle { HalfExtent = half });
                }
                else
                {
                    SpawnCubeObstacle(em, position, cubeSize, half, coord);
                }

                state.Obstacles.Add(new ObstacleInfo { Position = position, Half = half });
            }

            m_Loaded.Add(coord, state);
            ApplyChunkToGrid(ref grid, state);
            grid.GridVersion++;
            grid.FlowValid = 0;
        }

        void StartUnload(int2 coord, ref ObstacleGridData grid, EntityManager em)
        {
            if (!m_Loaded.TryGetValue(coord, out ChunkState state))
                return;

            m_Loaded.Remove(coord);

            if (ChunkMath.IsInsideWindow(coord, grid.WindowMinChunk))
            {
                ClearChunkCells(ref grid, coord);
                grid.GridVersion++;
                grid.FlowValid = 0;
            }

            if (state.Ground != Entity.Null && em.Exists(state.Ground))
                em.DestroyEntity(state.Ground);
            state.Ground = Entity.Null;

            state.Obstacles.Clear();

            // Keep DrainIndex if the chunk was already releasing grass; otherwise start fresh.
            if (state.DrainIndex > state.GrassEntities.Count)
                state.DrainIndex = 0;
            m_Unloading.Add(state);
            m_UnloadingCoords.Add(coord);
        }

        void DrainGrass(EntityManager em)
        {
            int budget = UnloadEntitiesPerStep;

            for (int i = m_Unloading.Count - 1; i >= 0 && budget > 0; i--)
            {
                ChunkState state = m_Unloading[i];
                if (!DrainChunkGrass(state, em, ref budget))
                    continue;

                m_Unloading.RemoveAt(i);
                m_UnloadingCoords.Remove(state.Coord);
                ReleaseState(state);
            }

            // Loaded chunks that drifted out of the camera view release their grass too.
            foreach (var pair in m_Loaded)
            {
                ChunkState state = pair.Value;
                if (!state.GrassDraining)
                    continue;

                if (!DrainChunkGrass(state, em, ref budget))
                    continue;

                ResetChunkGrass(state);
            }
        }

        static bool DrainChunkGrass(ChunkState state, EntityManager em, ref int budget)
        {
            List<Entity> entities = state.GrassEntities;

            while (state.DrainIndex < entities.Count && budget > 0)
            {
                Entity entity = entities[state.DrainIndex++];
                budget--;
                // Cut tufts are already destroyed by GrassDeadSystem.
                if (em.Exists(entity))
                    em.DestroyEntity(entity);
            }

            return state.DrainIndex >= entities.Count;
        }

        static void ResetChunkGrass(ChunkState state)
        {
            state.GrassEntities.Clear();
            state.DrainIndex = 0;
            state.GrassSpawned = 0;
            state.GrassRng = new Random(state.GrassSeed);
            state.GrassDraining = false;
        }

        void UpdateGrassActivity(in CameraViewState view)
        {
            foreach (var pair in m_Loaded)
            {
                ChunkState state = pair.Value;

                if (state.GrassActive)
                {
                    if (ChunkOverlapsView(in view, state.Coord, GrassReleaseMargin))
                        continue;

                    state.GrassActive = false;
                    if (state.GrassEntities.Count == 0)
                    {
                        ResetChunkGrass(state);
                    }
                    else
                    {
                        state.GrassDraining = true;
                        state.DrainIndex = 0;
                    }
                }
                else if (!state.GrassDraining &&
                         ChunkOverlapsView(in view, state.Coord, GrassActivateMargin))
                {
                    state.GrassActive = true;
                }
            }
        }

        static bool ChunkOverlapsView(in CameraViewState view, int2 coord, float margin)
        {
            if (view.Valid == 0)
                return true;

            float2 min = ChunkMath.ChunkOrigin(coord);
            float2 max = min + new float2(FieldSettings.ChunkSize, FieldSettings.ChunkSize);
            float2 center = (min + max) * 0.5f;

            // Any part of the chunk inside the expanded visible trapezoid.
            if (CameraViewMath.Contains(in view, min, margin) ||
                CameraViewMath.Contains(in view, new float2(max.x, min.y), margin) ||
                CameraViewMath.Contains(in view, max, margin) ||
                CameraViewMath.Contains(in view, new float2(min.x, max.y), margin) ||
                CameraViewMath.Contains(in view, center, margin))
                return true;

            // The visible trapezoid is small enough to sit completely inside the chunk.
            float2 grewMin = min - margin;
            float2 grewMax = max + margin;
            return InsideRect(view.Corner0, grewMin, grewMax) ||
                   InsideRect(view.Corner1, grewMin, grewMax) ||
                   InsideRect(view.Corner2, grewMin, grewMax) ||
                   InsideRect(view.Corner3, grewMin, grewMax);
        }

        static bool InsideRect(float2 point, float2 min, float2 max) =>
            point.x >= min.x && point.x <= max.x && point.y >= min.y && point.y <= max.y;

        void AddOwnerComponents(EntityManager em, Entity entity, int2 coord)
        {
            if (!em.HasComponent<RunScoped>(entity))
                em.AddComponentData(entity, new RunScoped());

            if (em.HasComponent<ChunkCoord>(entity))
                em.SetComponentData(entity, new ChunkCoord { Value = coord });
            else
                em.AddComponentData(entity, new ChunkCoord { Value = coord });
        }

        void SpawnCubeObstacle(EntityManager em, float2 position, float size, float half, int2 coord)
        {
            // Shared render resources for every procedural cube obstacle (built lazily once).
            if (!m_CubeRenderDataReady)
            {
                var mesh = PrimitiveRenderData.CubeMesh;
                var material = PrimitiveRenderData.ObstacleMaterial;
                m_CubeRenderMeshArray = PrimitiveRenderData.CreateRenderMeshArray(mesh, material);
                m_CubeRenderDescription = PrimitiveRenderData.CreateStaticDescription();
                m_CubeRenderDataReady = true;
            }

            Entity entity = em.CreateEntity();
            var transform = LocalTransform.FromPositionRotationScale(
                new float3(position.x, half, position.y), quaternion.identity, size);

            em.AddComponentData(entity, transform);
            em.AddComponentData(entity, new LocalToWorld { Value = transform.ToMatrix() });
            em.AddComponentData(entity, new RunScoped());
            em.AddComponentData(entity, new ChunkCoord { Value = coord });
            em.AddComponentData(entity, new GridObstacle { HalfExtent = half });
            em.AddSharedComponent(entity, new PhysicsWorldIndex(0));

            // LocalTransform.Scale enlarges the unit cube for both render mesh and physics
            // collider; keep the geometry at unit size so both match GridObstacle.HalfExtent.
            // One shared collider blob for every cube obstacle, disposed with this system.
            if (!m_CubeObstacleCollider.IsCreated)
            {
                var geometry = new BoxGeometry
                {
                    Orientation = quaternion.identity,
                    Size = new float3(1f, 1f, 1f)
                };
                m_CubeObstacleCollider = Unity.Physics.BoxCollider.Create(geometry);
            }
            em.AddComponentData(entity, new PhysicsCollider { Value = m_CubeObstacleCollider });
            RenderMeshUtility.AddComponents(entity, em, m_CubeRenderDescription, m_CubeRenderMeshArray,
                MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0));
        }

        // ---------------------------------------------------------------------------------------------
        // Grass streaming
        // ---------------------------------------------------------------------------------------------

        void FillGrass(
            ref ObstacleGridData grid,
            EntityManager em,
            in GrassSpawner spawner,
            int2 playerChunk,
            float2 playerXZ)
        {
            if (!m_GrassPrefabPrepared)
            {
                PrepareGrassPrefab(em, in spawner);
                m_GrassPrefabPrepared = true;
            }

            int maxAlive = math.min(spawner.MaxAlive, FieldSettings.MaxGrassCount);
            int alive = m_GrassQuery.CalculateEntityCount();
            int budget = math.min(spawner.SpawnPerStep, maxAlive - alive);
            if (budget <= 0)
                return;

            m_GrassOrder.Clear();
            foreach (var pair in m_Loaded)
            {
                ChunkState state = pair.Value;
                if (state.GrassActive && !state.GrassDraining && state.GrassSpawned < state.GrassTarget)
                    m_GrassOrder.Add(state);
            }

            if (m_GrassOrder.Count == 0)
                return;

            // Water-filling order: fill the chunk with the lowest Spawned/Target ratio first, so
            // the global grass budget spreads evenly over every active (visible) chunk instead of
            // one chunk monopolising the budget until it reaches its full target. Ties prefer
            // chunks closer to the player (faster visual fill where the mower actually is).
            m_GrassOrderPlayerChunk = playerChunk;
            SortGrassOrder();

            float chunkSize = FieldSettings.ChunkSize;

            for (int c = 0; c < m_GrassOrder.Count && budget > 0; c++)
            {
                ChunkState state = m_GrassOrder[c];
                int slots = math.min(budget, state.GrassTarget - state.GrassSpawned);
                if (slots <= 0)
                    continue;

                float2 origin = ChunkMath.ChunkOrigin(state.Coord);
                EnsureGrassPointsCapacity(slots);
                var points = m_GrassPoints;
                var rng = state.GrassRng;
                int count = 0;

                for (int i = 0; i < slots; i++)
                {
                    bool found = false;
                    float2 position = default;

                    for (int attempt = 0; attempt < MaxGrassAttemptsPerTuft && !found; attempt++)
                    {
                        position = origin + new float2(rng.NextFloat(0f, chunkSize), rng.NextFloat(0f, chunkSize));

                        if (IsBlockedInGrid(in grid, position))
                            continue;

                        // Do not spawn inside the mower's body.
                        if (math.distancesq(position, playerXZ) < 1f)
                            continue;

                        found = true;
                    }

                    if (!found)
                        continue;

                    points[count++] = new GrassPoint
                    {
                        Position = position,
                        Rotation = quaternion.RotateY(rng.NextFloat(0f, math.PI * 2f)),
                        Scale = rng.NextFloat(spawner.MinScale, spawner.MaxScale),
                        Speed = rng.NextFloat(spawner.MinSpeed, spawner.MaxSpeed)
                    };
                }

                state.GrassRng = rng;

                if (count > 0)
                    SpawnGrassBatch(em, in spawner, points, count, state);

                // Every slot counts against the chunk target, even if no free cell was found
                // (e.g. blocked by an obstacle), so a chunk always finishes filling.
                state.GrassSpawned += slots;
                budget -= slots;
            }
        }

        int CompareGrassOrder(ChunkState a, ChunkState b)
        {
            long left = (long)a.GrassSpawned * b.GrassTarget;
            long right = (long)b.GrassSpawned * a.GrassTarget;
            int cmp = left.CompareTo(right);
            if (cmp != 0)
                return cmp;

            float da = math.lengthsq((float2)(a.Coord - m_GrassOrderPlayerChunk));
            float db = math.lengthsq((float2)(b.Coord - m_GrassOrderPlayerChunk));
            return da.CompareTo(db);
        }

        // Insertion sorts: List<T>.Sort(Comparison<T>) allocates a comparison wrapper, and
        // both lists hold at most a few dozen elements.
        void SortGrassOrder()
        {
            for (int i = 1; i < m_GrassOrder.Count; i++)
            {
                ChunkState key = m_GrassOrder[i];
                int j = i - 1;
                while (j >= 0 && CompareGrassOrder(key, m_GrassOrder[j]) < 0)
                {
                    m_GrassOrder[j + 1] = m_GrassOrder[j];
                    j--;
                }
                m_GrassOrder[j + 1] = key;
            }
        }

        void SortCandidates()
        {
            for (int i = 1; i < m_Candidates.Count; i++)
            {
                ChunkCandidate key = m_Candidates[i];
                int j = i - 1;
                while (j >= 0 && key.DistanceSq < m_Candidates[j].DistanceSq)
                {
                    m_Candidates[j + 1] = m_Candidates[j];
                    j--;
                }
                m_Candidates[j + 1] = key;
            }
        }

        void EnsureGrassPointsCapacity(int required)
        {
            if (m_GrassPoints.IsCreated && m_GrassPoints.Length >= required)
                return;

            int capacity = math.max(required, 16);
            if (m_GrassPoints.IsCreated)
            {
                capacity = math.max(required, m_GrassPoints.Length * 2);
                m_GrassPoints.Dispose();
            }

            m_GrassPoints = new NativeArray<GrassPoint>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        void PrepareGrassPrefab(EntityManager em, in GrassSpawner spawner)
        {
            Entity prefab = spawner.Prefab;

            if (m_HasEditorRenderDataType && em.HasComponent(prefab, m_EditorRenderDataType))
                em.RemoveComponent(prefab, m_EditorRenderDataType);

            if (!em.HasComponent<GrassIdle>(prefab))
                em.AddComponent<GrassIdle>(prefab);
            if (!em.HasComponent<GrassFlee>(prefab))
                em.AddComponent<GrassFlee>(prefab);
            if (!em.HasComponent<GrassDead>(prefab))
                em.AddComponent<GrassDead>(prefab);
            if (!em.HasComponent<Grass>(prefab))
                em.AddComponent<Grass>(prefab);

            em.SetComponentEnabled<GrassIdle>(prefab, true);
            em.SetComponentEnabled<GrassFlee>(prefab, false);
            em.SetComponentEnabled<GrassDead>(prefab, false);

            if (em.HasComponent<Game.Core.Components.AnimationState>(prefab))
            {
                var animationState = em.GetComponentData<Game.Core.Components.AnimationState>(prefab);
                animationState.CurrentClipID = spawner.IdleClipID;
                em.SetComponentData(prefab, animationState);
            }

            if (em.HasComponent<AnimationTransition>(prefab))
                em.SetComponentData(prefab, new AnimationTransition());
        }

        static void SpawnGrassBatch(
            EntityManager em,
            in GrassSpawner spawner,
            NativeArray<GrassPoint> points,
            int count,
            ChunkState state)
        {
            var prefabTransform = em.GetComponentData<LocalTransform>(spawner.Prefab);

            // Instantiate one by one: avoids allocating a temporary NativeArray<Entity> per batch.
            for (int i = 0; i < count; i++)
            {
                GrassPoint point = points[i];
                var transform = LocalTransform.FromPositionRotationScale(
                    new float3(point.Position.x, spawner.SpawnHeight, point.Position.y),
                    point.Rotation,
                    prefabTransform.Scale * point.Scale);

                Entity entity = em.Instantiate(spawner.Prefab);
                em.SetComponentData(entity, transform);
                if (em.HasComponent<LocalToWorld>(entity))
                    em.SetComponentData(entity, new LocalToWorld { Value = transform.ToMatrix() });

                if (!em.HasComponent<RunScoped>(entity))
                    em.AddComponentData(entity, new RunScoped());

                if (em.HasComponent<ChunkCoord>(entity))
                    em.SetComponentData(entity, new ChunkCoord { Value = state.Coord });
                else
                    em.AddComponentData(entity, new ChunkCoord { Value = state.Coord });

                em.SetComponentData(entity, new Grass { Speed = point.Speed });
                state.GrassEntities.Add(entity);
            }
        }

        static bool IsBlockedInGrid(in ObstacleGridData grid, float2 position)
        {
            int x = (int)math.floor((position.x - grid.Origin.x) / grid.CellSize);
            int z = (int)math.floor((position.y - grid.Origin.y) / grid.CellSize);

            if (x < 0 || z < 0 || x >= grid.Size.x || z >= grid.Size.y)
                return true;

            return grid.Blocked[z * grid.Size.x + x] != 0;
        }

        protected override void OnDestroy()
        {
            if (m_CubeObstacleCollider.IsCreated)
                m_CubeObstacleCollider.Dispose();

            if (m_GrassPoints.IsCreated)
                m_GrassPoints.Dispose();

            m_Loaded.Clear();
            m_Unloading.Clear();
            m_UnloadingCoords.Clear();
            m_StatePool.Clear();
        }
    }
}
