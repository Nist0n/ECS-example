using System;
using Game.Core.Components;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before physics. Spawns grass tufts in batches across the whole field until
    /// <see cref="GrassSpawner.MaxAlive"/> is reached. Unlike rocks, grass is allowed to appear
    /// on-screen. Positions and scales come from the run RNG for determinism; positions inside
    /// blocked grid cells are rejected.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct GrassSpawnSystem : ISystem
    {
        const int MaxAttemptsPerTuft = 8;

        EntityQuery m_GrassQuery;
        bool m_PrefabStripped;
        ComponentType m_EditorRenderDataType;
        bool m_HasEditorRenderDataType;

        struct SpawnPoint
        {
            public float2 Position;
            public quaternion Rotation;
            public float Scale;
            public float Speed;
        }

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<ObstacleGridData>();
            state.RequireForUpdate<GrassSpawner>();

            m_GrassQuery = state.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Grass>());

            // Prefabs baked from a subscene carry the editor-only scene culling mask, which makes
            // runtime instances render in the Scene view but get culled by the Game camera.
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

        public void OnUpdate(ref SystemState state)
        {
            var runState = SystemAPI.GetSingletonRW<RunState>();
            if (runState.ValueRO.Phase != RunPhase.Playing)
                return;

            var spawner = SystemAPI.GetSingleton<GrassSpawner>();
            if (spawner.Prefab == Entity.Null)
                return;

            if (!m_PrefabStripped)
            {
                m_PrefabStripped = true;
                if (m_HasEditorRenderDataType && state.EntityManager.HasComponent(spawner.Prefab, m_EditorRenderDataType))
                    state.EntityManager.RemoveComponent(spawner.Prefab, m_EditorRenderDataType);
            }

            int maxAlive = math.min(spawner.MaxAlive, FieldSettings.MaxGrassCount);
            int alive = m_GrassQuery.CalculateEntityCount();
            int toSpawn = math.min(spawner.SpawnPerStep, maxAlive - alive);
            if (toSpawn <= 0)
                return;

            var playerPosition = SystemAPI.GetComponent<LocalTransform>(
                SystemAPI.GetSingletonEntity<PlayerTag>()).Position;
            var grid = SystemAPI.GetSingleton<ObstacleGridData>();

            float limit = FieldSettings.HalfExtent - FieldSettings.CellSize;
            float2 playerXZ = playerPosition.xz;

            var points = new NativeArray<SpawnPoint>(toSpawn, Allocator.Temp);
            var rng = runState.ValueRO.Rng;
            int pointCount = 0;

            for (int i = 0; i < toSpawn; i++)
            {
                bool found = false;
                float2 position = default;

                for (int attempt = 0; attempt < MaxAttemptsPerTuft && !found; attempt++)
                {
                    position = new float2(rng.NextFloat(-limit, limit), rng.NextFloat(-limit, limit));

                    if (IsBlocked(grid, position))
                        continue;

                    // Do not spawn inside the mower's body.
                    if (math.distancesq(position, playerXZ) < 1f)
                        continue;

                    found = true;
                }

                if (!found)
                    continue;

                points[pointCount++] = new SpawnPoint
                {
                    Position = position,
                    Rotation = quaternion.RotateY(rng.NextFloat(0f, math.PI * 2f)),
                    Scale = rng.NextFloat(spawner.MinScale, spawner.MaxScale),
                    Speed = rng.NextFloat(spawner.MinSpeed, spawner.MaxSpeed)
                };
            }

            runState.ValueRW.Rng = rng;

            if (pointCount == 0)
            {
                points.Dispose();
                return;
            }

            SpawnBatch(state.EntityManager, in spawner, points, pointCount);
            points.Dispose();
        }

        static void SpawnBatch(
            EntityManager entityManager,
            in GrassSpawner spawner,
            NativeArray<SpawnPoint> points,
            int count)
        {
            var prefabTransform = entityManager.GetComponentData<LocalTransform>(spawner.Prefab);
            bool prefabHasGrass = entityManager.HasComponent<Grass>(spawner.Prefab);
            var entities = entityManager.Instantiate(spawner.Prefab, count, Allocator.Temp);

            for (int i = 0; i < count; i++)
            {
                var point = points[i];
                var transform = LocalTransform.FromPositionRotationScale(
                    new float3(point.Position.x, spawner.SpawnHeight, point.Position.y),
                    point.Rotation,
                    prefabTransform.Scale * point.Scale);

                var entity = entities[i];
                entityManager.SetComponentData(entity, transform);
                if (entityManager.HasComponent<LocalToWorld>(entity))
                    entityManager.SetComponentData(entity, new LocalToWorld { Value = transform.ToMatrix() });

                var grass = new Grass { Speed = point.Speed };
                if (prefabHasGrass)
                    entityManager.SetComponentData(entity, grass);
                else
                    entityManager.AddComponentData(entity, grass);
            }

            entities.Dispose();
        }

        static bool IsBlocked(in ObstacleGridData grid, float2 position)
        {
            int x = (int)math.floor((position.x - grid.Origin.x) / grid.CellSize);
            int z = (int)math.floor((position.y - grid.Origin.y) / grid.CellSize);

            if (x < 0 || z < 0 || x >= grid.Size.x || z >= grid.Size.y)
                return true;

            return grid.Blocked[z * grid.Size.x + x] != 0;
        }
    }
}
