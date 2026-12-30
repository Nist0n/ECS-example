using Game.Core.Components;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before physics. Spawns the configured prefab over time on a ring around the
    /// mower that is outside the camera rectangle. Positions come from the run RNG for
    /// determinism. Spawned instances receive the movement/physics components needed by
    /// <see cref="RockMoveSystem"/>; missing ones are added automatically.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct PrefabSpawnSystem : ISystem
    {
        const float FirstSpawnDelay = 1.5f;
        const float SpawnInterval = 1.4f;
        const float SpawnMargin = 3f;

        EntityQuery m_SpawnedQuery;
        float m_Timer;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<ObstacleGridData>();
            state.RequireForUpdate<PrefabSpawner>();

            m_SpawnedQuery = state.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Rock>());
            m_Timer = FirstSpawnDelay;
        }

        public void OnUpdate(ref SystemState state)
        {
            var runState = SystemAPI.GetSingletonRW<RunState>();
            runState.ValueRW.RunTime += SystemAPI.Time.DeltaTime;

            if (runState.ValueRO.Phase != RunPhase.Playing)
                return;

            var spawner = SystemAPI.GetSingleton<PrefabSpawner>();
            if (spawner.Prefab == Entity.Null)
                return;

            if (m_SpawnedQuery.CalculateEntityCount() >= spawner.MaxAlive)
                return;

            m_Timer -= SystemAPI.Time.DeltaTime;
            if (m_Timer > 0f)
                return;
            m_Timer = SpawnInterval;

            var playerPosition = SystemAPI.GetComponent<LocalTransform>(
                SystemAPI.GetSingletonEntity<PlayerTag>()).Position;
            var grid = SystemAPI.GetSingleton<ObstacleGridData>();

            var camera = UnityEngine.Camera.main;
            float aspect = camera != null ? camera.aspect : 16f / 9f;
            float halfWidth = FieldSettings.CameraZoom * aspect;
            float pitchRad = math.radians(FieldSettings.CameraPitchDegrees);
            float halfHeight = FieldSettings.CameraZoom / math.max(math.sin(pitchRad), 0.1f);
            float minDistance = math.sqrt(halfWidth * halfWidth + halfHeight * halfHeight) + SpawnMargin;
            float limit = FieldSettings.HalfExtent - SpawnMargin;
            float2 playerXZ = playerPosition.xz;

            var rng = runState.ValueRO.Rng;
            bool found = false;
            float2 spawnPosition = default;
            float speed = 0f;

            for (int attempt = 0; attempt < 64 && !found; attempt++)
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

                candidate = SnapToCellCenter(grid, candidate);
                if (IsBlocked(grid, candidate))
                    continue;

                spawnPosition = candidate;
                speed = rng.NextFloat(spawner.MinSpeed, spawner.MaxSpeed);
                found = true;
            }

            runState.ValueRW.Rng = rng;

            if (!found)
                return;

            SpawnPrefab(state.EntityManager, spawner, spawnPosition, speed);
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

        static void SpawnPrefab(EntityManager entityManager, in PrefabSpawner spawner, float2 position, float speed)
        {
            var entity = entityManager.Instantiate(spawner.Prefab);

            // Keep the prefab's rotation/scale, only override its XZ/Y position.
            var transform = entityManager.GetComponentData<LocalTransform>(entity);
            transform.Position = new float3(position.x, spawner.SpawnHeight, position.y);
            entityManager.SetComponentData(entity, transform);

            if (entityManager.HasComponent<LocalToWorld>(entity))
                entityManager.SetComponentData(entity, new LocalToWorld { Value = transform.ToMatrix() });

            var rock = new Rock
            {
                Radius = spawner.Radius,
                Speed = speed,
                SpawnPosition = transform.Position
            };

            if (entityManager.HasComponent<Rock>(entity))
                entityManager.SetComponentData(entity, rock);
            else
                entityManager.AddComponentData(entity, rock);

            // Kinemation prefabs only have animation/render components. Add the physics
            // pieces required by RockMoveSystem unless the prefab already provides them.
            if (!entityManager.HasComponent<PhysicsVelocity>(entity))
                entityManager.AddComponentData(entity, new PhysicsVelocity());

            if (!entityManager.HasComponent<PhysicsWorldIndex>(entity))
                entityManager.AddSharedComponent(entity, new PhysicsWorldIndex(0));

            if (!entityManager.HasComponent<PhysicsMass>(entity))
                entityManager.AddComponentData(entity,
                    PhysicsMass.CreateDynamic(MassProperties.CreateSphere(spawner.Radius), 1f));

            if (!entityManager.HasComponent<PhysicsGravityFactor>(entity))
                entityManager.AddComponentData(entity, new PhysicsGravityFactor { Value = 0f });

            if (!entityManager.HasComponent<PhysicsCollider>(entity))
            {
                var rockMaterial = new Material
                {
                    Friction = 0.1f,
                    Restitution = 0f,
                    FrictionCombinePolicy = Material.CombinePolicy.Minimum,
                    RestitutionCombinePolicy = Material.CombinePolicy.Minimum
                };
                var geometry = new SphereGeometry { Center = float3.zero, Radius = spawner.Radius };
                entityManager.AddComponentData(entity, new PhysicsCollider
                {
                    Value = SphereCollider.Create(geometry, CollisionFilter.Default, rockMaterial)
                });
            }
        }
    }
}
