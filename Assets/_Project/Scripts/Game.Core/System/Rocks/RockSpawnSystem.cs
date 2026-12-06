using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Rendering;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Gameplay (VariableRate, managed). Spawns placeholder sphere rocks over time on a ring
    /// around the mower that is guaranteed to be outside the camera rectangle, pulling positions
    /// from <see cref="RunState.Rng"/> for determinism. Rocks are capped so a run stays readable.
    /// AGENTS.md §4.5 (WaveDirector analog) / §9.1 п.8.
    /// </summary>
    [UpdateInGroup(typeof(GameplaySystemGroup))]
    public partial struct RockSpawnSystem : ISystem
    {
        const float FirstSpawnDelay = 1.5f;
        const float SpawnInterval = 1.4f;
        const int MaxRocks = 30;
        const float SpawnMargin = 3f;

        EntityQuery m_RockQuery;
        float m_Timer;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<ObstacleGridData>();

            m_RockQuery = state.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Rock>());
            m_Timer = FirstSpawnDelay;
        }

        public void OnUpdate(ref SystemState state)
        {
            var runState = SystemAPI.GetSingletonRW<RunState>();
            float dt = SystemAPI.Time.DeltaTime;
            runState.ValueRW.RunTime += dt;

            if (runState.ValueRO.Phase != RunPhase.Playing)
                return;

            if (m_RockQuery.CalculateEntityCount() >= MaxRocks)
                return;

            m_Timer -= dt;
            if (m_Timer > 0f)
                return;
            m_Timer = SpawnInterval;

            var playerPosition = SystemAPI.GetComponent<LocalTransform>(
                SystemAPI.GetSingletonEntity<PlayerTag>()).Position;
            var grid = SystemAPI.GetSingleton<ObstacleGridData>();

            var camera = UnityEngine.Camera.main;
            float aspect = camera != null ? camera.aspect : 16f / 9f;
            float halfWidth = FieldSettings.CameraZoom * aspect;
            float halfHeight = FieldSettings.CameraZoom;
            float minDistance = math.sqrt(halfWidth * halfWidth + halfHeight * halfHeight) + SpawnMargin;
            float limit = FieldSettings.HalfExtent - SpawnMargin;
            float2 playerXZ = playerPosition.xz;

            var rng = runState.ValueRO.Rng;
            bool found = false;
            float2 spawnPosition = default;
            float speed = 0f;

            for (int attempt = 0; attempt < 32 && !found; attempt++)
            {
                float angle = rng.NextFloat(0f, math.PI * 2f);
                float distance = minDistance + rng.NextFloat(0f, 9f);
                float2 candidate = playerXZ + new float2(math.cos(angle), math.sin(angle)) * distance;

                if (math.abs(candidate.x) > limit || math.abs(candidate.y) > limit)
                    continue;

                // Must be outside the visible rectangle (spawn only off-camera).
                float2 relative = candidate - playerXZ;
                if (math.abs(relative.x) < halfWidth + 1f && math.abs(relative.y) < halfHeight + 1f)
                    continue;

                // Snap to a cell centre so the "cell is free" test below is exactly the rock's
                // clearance guarantee (blocked cells are centres within rock radius + margin of a box).
                candidate = SnapToCellCenter(grid, candidate);

                if (IsBlocked(grid, candidate))
                    continue;

                spawnPosition = candidate;
                speed = rng.NextFloat(2.6f, 4.2f);
                found = true;
            }

            runState.ValueRW.Rng = rng;

            if (!found)
                return;

            SpawnRock(state.EntityManager, spawnPosition, speed);
        }

        static float2 SnapToCellCenter(in ObstacleGridData grid, float2 position)
        {
            int x = (int)math.floor((position.x - grid.Origin.x) / grid.CellSize);
            int z = (int)math.floor((position.y - grid.Origin.y) / grid.CellSize);
            x = math.clamp(x, 0, grid.Size.x - 1);
            z = math.clamp(z, 0, grid.Size.y - 1);

            return grid.Origin + (new float2(x, z) + 0.5f) * grid.CellSize;
        }

        static bool IsBlocked(in ObstacleGridData grid, float2 position)
        {
            int x = (int)math.floor((position.x - grid.Origin.x) / grid.CellSize);
            int z = (int)math.floor((position.y - grid.Origin.y) / grid.CellSize);

            if (x < 0 || z < 0 || x >= grid.Size.x || z >= grid.Size.y)
                return true;

            return grid.Blocked[z * grid.Size.x + x] != 0;
        }

        static void SpawnRock(EntityManager entityManager, float2 position, float speed)
        {
            var mesh = PrimitiveRenderData.SphereMesh;
            var material = PrimitiveRenderData.RockMaterial;
            var renderMeshArray = PrimitiveRenderData.CreateRenderMeshArray(mesh, material);
            var description = PrimitiveRenderData.CreateStaticDescription();

            var entity = entityManager.CreateEntity();

            var transform = LocalTransform.FromPosition(new float3(position.x, FieldSettings.RockRadius, position.y));
            entityManager.AddComponentData(entity, transform);
            entityManager.AddComponentData(entity, new LocalToWorld { Value = transform.ToMatrix() });
            entityManager.AddComponentData(entity, new Rock
            {
                Radius = FieldSettings.RockRadius,
                Speed = speed,
                SpawnPosition = transform.Position
            });

            entityManager.AddSharedComponent(entity, new PhysicsWorldIndex(0));
            entityManager.AddComponentData(entity, new PhysicsVelocity());
            entityManager.AddComponentData(entity,
                PhysicsMass.CreateDynamic(MassProperties.CreateSphere(FieldSettings.RockRadius), 1f));
            entityManager.AddComponentData(entity, new PhysicsGravityFactor { Value = 0f });

            // Low friction so a rock sliding between two obstacles keeps its tangential velocity
            // instead of being braked to a stop by opposing wall contact forces (wedging).
            var rockMaterial = new Material
            {
                Friction = 0.1f,
                Restitution = 0f,
                FrictionCombinePolicy = Material.CombinePolicy.Minimum,
                RestitutionCombinePolicy = Material.CombinePolicy.Minimum
            };
            var geometry = new SphereGeometry { Center = float3.zero, Radius = FieldSettings.RockRadius };
            entityManager.AddComponentData(entity, new PhysicsCollider
            {
                Value = SphereCollider.Create(geometry, CollisionFilter.Default, rockMaterial)
            });

            RenderMeshUtility.AddComponents(entity, entityManager, description, renderMeshArray,
                MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0));
        }
    }
}
