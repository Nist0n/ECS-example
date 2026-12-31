using Game.Core.Components;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before <see cref="RockLifecycleSystem"/> and before physics. Checks whether a
    /// rock sphere touches the mower's box collider (the same world-space box MowerSpawnSystem
    /// creates) and raises <see cref="Rock.HitMower"/>. RockLifecycleSystem then requests damage
    /// and removes the rock. Runs on the transforms produced by the previous physics step, so no
    /// trigger components or prefab changes are needed.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(RockLifecycleSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct RockContactSystem : ISystem
    {
        /// <summary>Extra gap treated as contact, covering the solver separating bodies by a tiny amount.</summary>
        const float ContactSkin = 0.05f;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<Rock>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<MowerSpawner>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (SystemAPI.GetSingleton<RunState>().Phase != RunPhase.Playing)
                return;

            Entity mower = SystemAPI.GetSingletonEntity<PlayerTag>();
            if (SystemAPI.HasComponent<MowerDead>(mower) &&
                state.EntityManager.IsComponentEnabled<MowerDead>(mower))
                return;

            var spawner = SystemAPI.GetSingleton<MowerSpawner>();
            var mowerTransform = SystemAPI.GetComponent<LocalTransform>(mower);

            var job = new RockContactJob
            {
                MowerPosition = mowerTransform.Position,
                MowerRotation = mowerTransform.Rotation,
                InverseMowerRotation = math.inverse(mowerTransform.Rotation),
                BoxSize = spawner.ColliderSize,
                ContactSkin = ContactSkin
            };
            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct RockContactJob : IJobEntity
        {
            public float3 MowerPosition;
            public quaternion MowerRotation;
            public quaternion InverseMowerRotation;
            public float3 BoxSize;
            public float ContactSkin;

            void Execute(ref Rock rock, in LocalTransform transform)
            {
                if (rock.HitMower != 0)
                    return;

                // The mower's physics box is centred half its height above the root pivot.
                float3 localCenter = new float3(0f, BoxSize.y * 0.5f, 0f);
                float3 boxCenter = MowerPosition + math.mul(MowerRotation, localCenter);
                float3 local = math.mul(InverseMowerRotation, transform.Position - boxCenter);
                float3 half = BoxSize * 0.5f;
                float3 closest = math.clamp(local, -half, half);

                float contactRadius = rock.Radius + ContactSkin;
                if (math.distancesq(local, closest) <= contactRadius * contactRadius)
                    rock.HitMower = 1;
            }
        }
    }
}
