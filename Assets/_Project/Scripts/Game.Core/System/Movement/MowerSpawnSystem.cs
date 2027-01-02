using System;
using Game.Core.Components;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Scenes;
using Unity.Transforms;
using UnityEngine;

namespace Game.Core.Systems
{
    /// <summary>
    /// Initialization. Spawns the mower from the prefab assigned in
    /// <c>MowerSpawnerAuthoring</c> (Field subscene) and attaches the gameplay components:
    /// PlayerTag, MowerStats, DashState, health/damage buffer, the four enableable state
    /// components (Idle enabled) and the dynamic physics body. Runs once per world.
    /// Does NOT create any prefab/object itself — the prefab is supplied by the user.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial struct MowerSpawnSystem : ISystem
    {
        bool m_Done;
        bool m_Prepared;
        int m_LastGeneration;
        bool m_WarnedMissingSpawner;
        bool m_WarnedMissingPrefab;
        ComponentType m_EditorRenderDataType;
        bool m_HasEditorRenderDataType;
        EntityQuery m_PlayerQuery;
        EntityQuery m_SceneQuery;

        public void OnCreate(ref SystemState state)
        {
            m_LastGeneration = int.MinValue;
            m_HasEditorRenderDataType = TryFindEditorRenderDataType(out Type editorRenderDataType);
            if (m_HasEditorRenderDataType)
                m_EditorRenderDataType = new ComponentType(editorRenderDataType);
            m_PlayerQuery = state.GetEntityQuery(ComponentType.ReadOnly<PlayerTag>());
            m_SceneQuery = state.GetEntityQuery(ComponentType.ReadOnly<SceneReference>());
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
            if (!SystemAPI.TryGetSingleton<RunState>(out RunState runState) ||
                runState.Phase != RunPhase.Playing)
                return;

            // GameFlowSystem bumps Generation after destroying the old run. Drop the per-run
            // "already spawned" flag while keeping the once-per-world prefab preparation.
            if (runState.Generation != m_LastGeneration)
            {
                m_LastGeneration = runState.Generation;
                m_Done = false;
            }

            if (m_Done)
                return;

            // Idempotency: spawn only if no player exists yet.
            if (!m_PlayerQuery.IsEmptyIgnoreFilter)
            {
                m_Done = true;
                return;
            }

            if (!SystemAPI.TryGetSingleton<MowerSpawner>(out MowerSpawner spawner))
            {
                // While a SubScene is still streaming in, the baked MowerSpawner is simply not
                // available yet: retry next frame instead of logging a false "missing" warning.
                if (SubSceneStreaming.IsStreamingPending(state.WorldUnmanaged, m_SceneQuery))
                    return;

                if (!m_WarnedMissingSpawner)
                {
                    Debug.LogWarning("MowerSpawnSystem: no MowerSpawner in the world. Add MowerSpawnerAuthoring to an object in the Field subscene and assign the mower prefab; the mower will not spawn.");
                    m_WarnedMissingSpawner = true;
                }
                return;
            }

            if (spawner.Prefab == Entity.Null)
            {
                if (!m_WarnedMissingPrefab)
                {
                    Debug.LogWarning("MowerSpawnSystem: the assigned mower prefab is null; the mower will not spawn.");
                    m_WarnedMissingPrefab = true;
                }
                return;
            }

            var em = state.EntityManager;

            // Prepare the prefab template once (editor-only scene data / stray baked child
            // physics / blade zone placement). This is a structural change on the prefab
            // template, so do it before instancing and before taking any entity references.
            if (!m_Prepared)
            {
                PreparePrefab(em, spawner.Prefab, m_EditorRenderDataType, m_HasEditorRenderDataType);
                m_Prepared = true;
            }

            Entity mower = em.Instantiate(spawner.Prefab);
            SetupMower(em, mower, in spawner);
            if (!em.HasComponent<RunScoped>(mower))
                em.AddComponentData(mower, new RunScoped());
            m_Done = true;
        }

        static void PreparePrefab(
            EntityManager em,
            Entity prefab,
            ComponentType editorRenderDataType,
            bool hasEditorRenderDataType)
        {
            bool hasZone = false;
            GrassBladeZone zone = default;
            bool rootHadZone = em.HasComponent<GrassBladeZone>(prefab);

            if (em.HasComponent<LinkedEntityGroup>(prefab))
            {
                // Copy the linked list first: removing components is a structural change.
                NativeArray<Entity> linked = em.GetBuffer<LinkedEntityGroup>(prefab).Reinterpret<Entity>().ToNativeArray(Allocator.Temp);
                try
                {
                    for (int i = 0; i < linked.Length; i++)
                    {
                        Entity child = linked[i];
                        if (child == prefab)
                            continue;

                        if (hasEditorRenderDataType && em.HasComponent(child, editorRenderDataType))
                            em.RemoveComponent(child, editorRenderDataType);

                        // The blade zone is authored on a prefab child. Move it to the prefab
                        // root so the spawned mower root owns it (GrassCutSystem reads it from
                        // the player entity) and other children are not affected.
                        if (em.HasComponent<GrassBladeZone>(child))
                        {
                            zone = em.GetComponentData<GrassBladeZone>(child);
                            hasZone = true;
                            em.RemoveComponent<GrassBladeZone>(child);
                        }

                        // Prefab children (e.g. the skinned mesh Collider) may be baked by
                        // Unity Physics as separate static bodies. The mower's dynamic body
                        // is added on the root in SetupMower, so strip stray physics.
                        if (em.HasComponent<PhysicsCollider>(child))
                            em.RemoveComponent<PhysicsCollider>(child);
                        if (em.HasComponent<PhysicsVelocity>(child))
                            em.RemoveComponent<PhysicsVelocity>(child);
                        if (em.HasComponent<PhysicsMass>(child))
                            em.RemoveComponent<PhysicsMass>(child);
                        if (em.HasComponent<PhysicsGravityFactor>(child))
                            em.RemoveComponent<PhysicsGravityFactor>(child);
                        if (em.HasComponent<PhysicsWorldIndex>(child))
                            em.RemoveComponent<PhysicsWorldIndex>(child);
                    }
                }
                finally
                {
                    linked.Dispose();
                }
            }
            else if (hasEditorRenderDataType && em.HasComponent(prefab, editorRenderDataType))
            {
                em.RemoveComponent(prefab, editorRenderDataType);
            }

            if (hasZone && !rootHadZone)
                em.AddComponentData(prefab, zone);
        }

        static void SetupMower(EntityManager em, Entity mower, in MowerSpawner spawner)
        {
            float scale = math.max(spawner.ModelScale, 0.001f);

            var transform = em.GetComponentData<LocalTransform>(mower);
            transform.Position = spawner.SpawnPosition;
            transform.Rotation = math.mul(
                quaternion.RotateY(math.radians(spawner.SpawnYawDegrees)),
                spawner.ModelRotationOffset);
            transform.Scale = scale;
            em.SetComponentData(mower, transform);
            if (em.HasComponent<LocalToWorld>(mower))
                em.SetComponentData(mower, new LocalToWorld { Value = transform.ToMatrix() });

            if (!em.HasComponent<PlayerTag>(mower))
                em.AddComponentData(mower, new PlayerTag());

            var stats = new MowerStats
            {
                MoveSpeed = spawner.MoveSpeed,
                DashCooldown = spawner.DashCooldown,
                DashSpeed = spawner.DashSpeed,
                DashTime = spawner.DashTime
            };
            if (em.HasComponent<MowerStats>(mower))
                em.SetComponentData(mower, stats);
            else
                em.AddComponentData(mower, stats);

            if (em.HasComponent<DashState>(mower))
                em.SetComponentData(mower, default(DashState));
            else
                em.AddComponentData(mower, new DashState());

            var health = new MowerHealth { Current = spawner.MaxHealth, Max = spawner.MaxHealth };
            if (em.HasComponent<MowerHealth>(mower))
                em.SetComponentData(mower, health);
            else
                em.AddComponentData(mower, health);

            if (em.HasComponent<MowerStateRequests>(mower))
                em.SetComponentData(mower, default(MowerStateRequests));
            else
                em.AddComponentData(mower, new MowerStateRequests());

            var stateData = new MowerStateData { JustEntered = 1, DamagedRemaining = 0f };
            if (em.HasComponent<MowerStateData>(mower))
                em.SetComponentData(mower, stateData);
            else
                em.AddComponentData(mower, stateData);

            if (!em.HasComponent<MowerDamageRequest>(mower))
                em.AddBuffer<MowerDamageRequest>(mower);
            else
                em.GetBuffer<MowerDamageRequest>(mower).Clear();

            if (!em.HasComponent<MowerStateEvent>(mower))
                em.AddBuffer<MowerStateEvent>(mower);
            else
                em.GetBuffer<MowerStateEvent>(mower).Clear();

            // State components: all four present, Idle enabled, entry flagged.
            if (!em.HasComponent<MowerIdle>(mower))
                em.AddComponent<MowerIdle>(mower);
            if (!em.HasComponent<MowerMove>(mower))
                em.AddComponent<MowerMove>(mower);
            if (!em.HasComponent<MowerDamaged>(mower))
                em.AddComponent<MowerDamaged>(mower);
            if (!em.HasComponent<MowerDead>(mower))
                em.AddComponent<MowerDead>(mower);

            em.SetComponentEnabled<MowerIdle>(mower, true);
            em.SetComponentEnabled<MowerMove>(mower, false);
            em.SetComponentEnabled<MowerDamaged>(mower, false);
            em.SetComponentEnabled<MowerDead>(mower, false);

            if (em.HasComponent<Game.Core.Components.AnimationState>(mower))
            {
                var animationState = em.GetComponentData<Game.Core.Components.AnimationState>(mower);
                animationState.CurrentClipID = spawner.IdleClipID;
                animationState.Time = 0f;
                animationState.Speed = 1f;
                em.SetComponentData(mower, animationState);

                if (em.HasComponent<Game.Core.Components.AnimationTransition>(mower))
                    em.SetComponentData(mower, default(Game.Core.Components.AnimationTransition));
            }
            else
            {
                Debug.LogWarning("MowerSpawnSystem: the assigned mower prefab has no AnimationState. Add Animator + AnimationClipsAuthoring/AnimationStateAuthoring/AnimationTransitionAuthoring to the prefab root to animate it.");
            }

            // Dynamic physics body on the root (gravity 0, heavy so rocks cannot shove it).
            // The root transform is scaled visually by ModelScale, and Unity Physics scales the
            // collider by LocalToWorld scale, so divide the geometry by scale to keep the
            // physical box equal to ColliderSize in world units.
            if (!em.HasComponent<PhysicsWorldIndex>(mower))
                em.AddSharedComponent(mower, new PhysicsWorldIndex(0));

            if (!em.HasComponent<PhysicsVelocity>(mower))
                em.AddComponentData(mower, new PhysicsVelocity());
            else
                em.SetComponentData(mower, default(PhysicsVelocity));

            // The root pivot sits on the ground (model pivot), so shift the box up by half its
            // height. Otherwise the collider starts overlapping the ground plane at y = 0.
            float3 boxSizeLocal = spawner.ColliderSize / scale;
            float3 boxCenterLocal = new float3(0f, boxSizeLocal.y * 0.5f, 0f);

            var massProperties = MassProperties.CreateBox(boxSizeLocal);
            massProperties.MassDistribution.Transform = new RigidTransform(quaternion.identity, boxCenterLocal);
            var mass = PhysicsMass.CreateDynamic(massProperties, 1000f);
            if (!em.HasComponent<PhysicsMass>(mower))
                em.AddComponentData(mower, mass);
            else
                em.SetComponentData(mower, mass);

            var gravity = new PhysicsGravityFactor { Value = 0f };
            if (!em.HasComponent<PhysicsGravityFactor>(mower))
                em.AddComponentData(mower, gravity);
            else
                em.SetComponentData(mower, gravity);

            var collider = new PhysicsCollider
            {
                Value = Unity.Physics.BoxCollider.Create(new BoxGeometry
                {
                    Center = boxCenterLocal,
                    Orientation = quaternion.identity,
                    Size = boxSizeLocal
                })
            };
            if (!em.HasComponent<PhysicsCollider>(mower))
                em.AddComponentData(mower, collider);
            else
                em.SetComponentData(mower, collider);
        }
    }
}
