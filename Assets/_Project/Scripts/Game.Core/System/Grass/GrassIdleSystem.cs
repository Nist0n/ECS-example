using Game.Core.Components;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep. Runs only for grass with <see cref="GrassIdle"/> enabled. When the mower comes
    /// within <see cref="GrassSpawner.FleeRadius"/>, switches the tuft to the fleeing state
    /// (<see cref="GrassIdle"/> off, <see cref="GrassFlee"/> on) and requests the flee animation clip.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(GrassCutSystem))]
    [UpdateBefore(typeof(GrassFleeSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct GrassIdleSystem : ISystem
    {
        const int ScanStride = 2;

        int m_Step;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<Grass>();
            state.RequireForUpdate<GrassSpawner>();
            state.RequireForUpdate<PlayerTag>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (SystemAPI.GetSingleton<RunState>().Phase != RunPhase.Playing)
                return;

            if ((m_Step++ % ScanStride) != 0)
                return;

            var spawner = SystemAPI.GetSingleton<GrassSpawner>();
            var playerPosition = SystemAPI.GetComponent<LocalTransform>(
                SystemAPI.GetSingletonEntity<PlayerTag>()).Position;

            var job = new GrassIdleJob
            {
                PlayerPosition = playerPosition.xz,
                FleeRadiusSq = spawner.FleeRadius * spawner.FleeRadius,
                FleeClipID = spawner.FleeClipID,
                TransitionDuration = spawner.TransitionDuration,
                FleeLookup = SystemAPI.GetComponentLookup<GrassFlee>(false),
                AnimationStateLookup = SystemAPI.GetComponentLookup<AnimationState>(true),
                AnimationTransitionLookup = SystemAPI.GetComponentLookup<AnimationTransition>(false)
            };

            // State jobs write enableable bits inside chunks, so run single-threaded to avoid races.
            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct GrassIdleJob : IJobEntity
        {
            public float2 PlayerPosition;
            public float FleeRadiusSq;
            public int FleeClipID;
            public float TransitionDuration;

            public ComponentLookup<GrassFlee> FleeLookup;
            [ReadOnly] public ComponentLookup<AnimationState> AnimationStateLookup;
            public ComponentLookup<AnimationTransition> AnimationTransitionLookup;

            void Execute(Entity entity, EnabledRefRW<GrassIdle> idle, in LocalTransform transform)
            {
                float2 away = transform.Position.xz - PlayerPosition;
                if (math.lengthsq(away) >= FleeRadiusSq)
                    return;

                idle.ValueRW = false;
                FleeLookup.SetComponentEnabled(entity, true);
                RequestClip(entity, FleeClipID);
            }

            void RequestClip(Entity entity, int clipId)
            {
                if (!AnimationStateLookup.TryGetComponent(entity, out var animationState))
                    return;

                if (!AnimationTransitionLookup.TryGetComponent(entity, out var transition))
                    return;

                var info = new TransitionInfo
                {
                    TargetClipID = clipId,
                    TargetTime = 0f,
                    Duration = TransitionDuration
                };
                AnimationUtilities.StartAnimationTransition(info, animationState, ref transition);
                AnimationTransitionLookup[entity] = transition;
            }
        }
    }
}
