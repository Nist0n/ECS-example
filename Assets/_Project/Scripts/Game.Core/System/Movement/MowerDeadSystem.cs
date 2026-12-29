using Game.Core.Components;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep. Runs only for the mower while <see cref="MowerDead"/> is enabled:
    /// keeps the mower stopped, consumes any requests, switches to the idle clip (if present)
    /// and emits the Dead entry event. The actual run-end hook lives in
    /// <see cref="MowerStateFeedbackSystem"/>.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(MowerDamagedSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct MowerDeadSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<MowerSpawner>();
            state.RequireForUpdate<MowerDead>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var spawner = SystemAPI.GetSingleton<MowerSpawner>();

            var job = new MowerDeadJob
            {
                IdleClipID = spawner.IdleClipID,
                TransitionDuration = spawner.TransitionDuration,
                AnimationStateLookup = SystemAPI.GetComponentLookup<AnimationState>(true),
                AnimationTransitionLookup = SystemAPI.GetComponentLookup<AnimationTransition>(false),
                EventLookup = SystemAPI.GetBufferLookup<MowerStateEvent>(false)
            };

            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct MowerDeadJob : IJobEntity
        {
            public int IdleClipID;
            public float TransitionDuration;

            [ReadOnly] public ComponentLookup<AnimationState> AnimationStateLookup;
            public ComponentLookup<AnimationTransition> AnimationTransitionLookup;
            public BufferLookup<MowerStateEvent> EventLookup;

            void Execute(
                Entity entity,
                EnabledRefRO<MowerDead> deadTag,
                ref PhysicsVelocity velocity,
                ref MowerStateRequests requests,
                ref MowerStateData stateData)
            {
                velocity.Linear = float3.zero;
                velocity.Angular = float3.zero;

                requests.Damage = 0;
                requests.Death = 0;

                if (stateData.JustEntered != 0)
                {
                    stateData.JustEntered = 0;
                    MowerStateUtilities.RequestClip(entity, IdleClipID, TransitionDuration,
                        AnimationStateLookup, AnimationTransitionLookup);
                    MowerStateUtilities.EmitStateEntered(entity, MowerState.Dead, EventLookup);
                }
            }
        }
    }
}
