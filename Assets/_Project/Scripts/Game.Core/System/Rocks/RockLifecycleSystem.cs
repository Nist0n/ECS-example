using System.Collections.Generic;
using Game.Core.Components;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, after <see cref="RockContactSystem"/> and before <see cref="MowerDamageSystem"/>.
    /// Owns the whole rock lifecycle:
    /// 1) hit rocks deal damage once and disappear;
    /// 2) every rock also relocates after its lifetime, so rocks cannot chase forever;
    /// 3) removed rocks sit in a timer queue and respawn in a random free cell outside the
    ///    camera around the player's current position;
    /// 4) while the pool is not full, fresh rocks are added at the original interval.
    /// Alive + pending never exceeds <see cref="PrefabSpawner.MaxAlive"/>. All timing and random
    /// choices use the run RNG and freeze outside RunPhase.Playing.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(RockContactSystem))]
    [UpdateBefore(typeof(MowerDamageSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial class RockLifecycleSystem : SystemBase
    {
        const float FirstSpawnDelay = 1.5f;
        const float SpawnInterval = 1.4f;
        const float SpawnMargin = 3f;
        const float RespawnRingExtra = 9f;

        readonly List<float> m_PendingDelays = new List<float>();

        EntityQuery m_RocksQuery;
        EntityQuery m_PlayerQuery;

        int m_Generation = int.MinValue;
        float m_SpawnTimer = FirstSpawnDelay;
        bool m_WarnedMissingPrefab;

        BlobAssetReference<Unity.Physics.Collider> m_RockCollider;
        float m_ColliderRadius = -1f;

        protected override void OnCreate()
        {
            RequireForUpdate<RunState>();
            RequireForUpdate<PlayerTag>();
            RequireForUpdate<ObstacleGridData>();
            RequireForUpdate<PrefabSpawner>();

            m_RocksQuery = GetEntityQuery(ComponentType.ReadWrite<Rock>(), ComponentType.ReadOnly<LocalTransform>());
            m_PlayerQuery = GetEntityQuery(ComponentType.ReadOnly<PlayerTag>());
        }

        protected override void OnDestroy()
        {
            if (m_RockCollider.IsCreated)
                m_RockCollider.Dispose();
        }

        protected override void OnUpdate()
        {
            var em = EntityManager;
            Entity runStateEntity = SystemAPI.GetSingletonEntity<RunState>();
            RunState runState = em.GetComponentData<RunState>(runStateEntity);

            // A new generation means GameFlowSystem reset the run: drop all pending respawns.
            if (runState.Generation != m_Generation)
            {
                m_Generation = runState.Generation;
                m_PendingDelays.Clear();
                m_SpawnTimer = FirstSpawnDelay;
                m_WarnedMissingPrefab = false;
            }

            if (runState.Phase != RunPhase.Playing)
                return;

            if (!SystemAPI.TryGetSingleton<PrefabSpawner>(out PrefabSpawner spawner) ||
                spawner.Prefab == Entity.Null)
            {
                if (!m_WarnedMissingPrefab)
                {
                    Debug.LogWarning("RockLifecycleSystem: no rock prefab assigned in PrefabSpawnerAuthoring; rocks will not spawn.");
                    m_WarnedMissingPrefab = true;
                }
                return;
            }

            if (!SystemAPI.TryGetSingleton<ObstacleGridData>(out ObstacleGridData grid))
                return;

            if (m_PlayerQuery.IsEmptyIgnoreFilter)
                return;

            // RockContactSystem runs in a job earlier this step; finish it before touching entities.
            Dependency.Complete();

            float dt = SystemAPI.Time.DeltaTime;
            runState.RunTime += dt;

            var rng = runState.Rng;
            Entity mower = m_PlayerQuery.GetSingletonEntity();
            float2 playerXZ = em.GetComponentData<LocalTransform>(mower).Position.xz;

            // Tick already-waiting respawns first, so newly removed rocks get their full delay.
            for (int i = 0; i < m_PendingDelays.Count; i++)
                m_PendingDelays[i] -= dt;

            // Retire rocks that touched the mower or ran out of lifetime.
            using (var rockEntities = m_RocksQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < rockEntities.Length; i++)
                {
                    Entity rockEntity = rockEntities[i];
                    Rock rock = em.GetComponentData<Rock>(rockEntity);

                    bool hit = rock.HitMower != 0;
                    rock.LifetimeRemaining -= dt;
                    bool expired = rock.LifetimeRemaining <= 0f;

                    if (!hit && !expired)
                    {
                        em.SetComponentData(rockEntity, rock);
                        continue;
                    }

                    if (hit)
                        MowerDamageSystem.RequestDamage(em, mower, spawner.Damage);

                    // Destroying the root cascades through LinkedEntityGroup (skin, bones, renderers).
                    em.DestroyEntity(rockEntity);
                    m_PendingDelays.Add(rng.NextFloat(spawner.MinRespawnDelay, spawner.MaxRespawnDelay));
                }
            }

            int alive = m_RocksQuery.CalculateEntityCount();

            // Respawn due rocks. If no free off-screen cell is found this step, the timer stays
            // at zero and the same entry is retried on the next step (the rock is not lost).
            for (int i = 0; i < m_PendingDelays.Count;)
            {
                if (m_PendingDelays[i] > 0f)
                {
                    i++;
                    continue;
                }

                if (!TryFindSpawnPosition(in grid, playerXZ, ref rng, out float2 position))
                {
                    i++;
                    continue;
                }

                SpawnRock(em, in spawner, position, ref rng);
                m_PendingDelays.RemoveAt(i);
                alive++;
            }

            // Initial fill of the arena. Alive + pending stays capped at MaxAlive.
            if (alive + m_PendingDelays.Count < spawner.MaxAlive)
            {
                m_SpawnTimer -= dt;
                if (m_SpawnTimer <= 0f)
                {
                    if (TryFindSpawnPosition(in grid, playerXZ, ref rng, out float2 position))
                    {
                        SpawnRock(em, in spawner, position, ref rng);
                        alive++;
                        m_SpawnTimer = SpawnInterval;
                    }
                    else
                    {
                        m_SpawnTimer = 0f;
                    }
                }
            }

            runState.Rng = rng;
            runState.RocksAlive = alive;
            em.SetComponentData(runStateEntity, runState);
        }

        void SpawnRock(EntityManager em, in PrefabSpawner spawner, float2 position, ref Unity.Mathematics.Random rng)
        {
            Entity entity = em.Instantiate(spawner.Prefab);

            var transform = em.GetComponentData<LocalTransform>(entity);
            transform.Position = new float3(position.x, spawner.SpawnHeight, position.y);
            em.SetComponentData(entity, transform);

            if (em.HasComponent<LocalToWorld>(entity))
                em.SetComponentData(entity, new LocalToWorld { Value = transform.ToMatrix() });

            if (!em.HasComponent<RunScoped>(entity))
                em.AddComponentData(entity, new RunScoped());

            var rock = new Rock
            {
                Radius = spawner.Radius,
                Speed = rng.NextFloat(spawner.MinSpeed, spawner.MaxSpeed),
                SpawnPosition = transform.Position,
                LifetimeRemaining = rng.NextFloat(spawner.MinLifetime, spawner.MaxLifetime)
            };

            if (em.HasComponent<Rock>(entity))
                em.SetComponentData(entity, rock);
            else
                em.AddComponentData(entity, rock);

            // Kinemation prefabs may only bring animation/render components. Add the physics
            // pieces required by RockMoveSystem unless the prefab already provides them.
            if (!em.HasComponent<PhysicsVelocity>(entity))
                em.AddComponentData(entity, new PhysicsVelocity());

            if (!em.HasComponent<PhysicsWorldIndex>(entity))
                em.AddSharedComponent(entity, new PhysicsWorldIndex(0));

            if (!em.HasComponent<PhysicsMass>(entity))
                em.AddComponentData(entity,
                    PhysicsMass.CreateDynamic(MassProperties.CreateSphere(spawner.Radius), 1f));

            if (!em.HasComponent<PhysicsGravityFactor>(entity))
                em.AddComponentData(entity, new PhysicsGravityFactor { Value = 0f });

            if (!em.HasComponent<PhysicsCollider>(entity))
            {
                // One shared blob for every rock; it is disposed together with this system.
                // Destroying rock entities must not dispose a collider still used by others.
                if (!m_RockCollider.IsCreated || math.abs(m_ColliderRadius - spawner.Radius) > 1e-5f)
                {
                    if (m_RockCollider.IsCreated)
                        m_RockCollider.Dispose();

                    var rockMaterial = new Unity.Physics.Material
                    {
                        Friction = 0.1f,
                        Restitution = 0f,
                        FrictionCombinePolicy = Unity.Physics.Material.CombinePolicy.Minimum,
                        RestitutionCombinePolicy = Unity.Physics.Material.CombinePolicy.Minimum
                    };
                    var geometry = new SphereGeometry { Center = float3.zero, Radius = spawner.Radius };
                    m_RockCollider = Unity.Physics.SphereCollider.Create(geometry, CollisionFilter.Default, rockMaterial);
                    m_ColliderRadius = spawner.Radius;
                }

                em.AddComponentData(entity, new PhysicsCollider { Value = m_RockCollider });
            }
        }

        static bool TryFindSpawnPosition(
            in ObstacleGridData grid,
            float2 playerXZ,
            ref Unity.Mathematics.Random rng,
            out float2 result)
        {
            result = default;

            var camera = Camera.main;
            float aspect = camera != null ? camera.aspect : 16f / 9f;
            float halfWidth = FieldSettings.CameraZoom * aspect;
            float pitchRad = math.radians(FieldSettings.CameraPitchDegrees);
            float halfHeight = FieldSettings.CameraZoom / math.max(math.sin(pitchRad), 0.1f);
            float minDistance = math.sqrt(halfWidth * halfWidth + halfHeight * halfHeight) + SpawnMargin;
            float limit = FieldSettings.HalfExtent - SpawnMargin;

            for (int attempt = 0; attempt < 64; attempt++)
            {
                float angle = rng.NextFloat(0f, math.PI * 2f);
                float distance = minDistance + rng.NextFloat(0f, RespawnRingExtra);
                float2 candidate = playerXZ + new float2(math.cos(angle), math.sin(angle)) * distance;

                if (math.abs(candidate.x) > limit || math.abs(candidate.y) > limit)
                    continue;

                // Respawn only outside the visible camera rectangle.
                float2 relative = candidate - playerXZ;
                if (math.abs(relative.x) < halfWidth + 1f && math.abs(relative.y) < halfHeight + 1f)
                    continue;

                candidate = SnapToCellCenter(in grid, candidate);
                if (IsBlocked(in grid, candidate))
                    continue;

                result = candidate;
                return true;
            }

            return false;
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
    }
}
