using Game.Core.Components;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep. Runs only for the mower while <see cref="MowerIdle"/> is enabled.
    /// Stops movement, handles incoming damage/death requests and switches to Move when the
    /// player gives movement input. On state entry requests the idle clip and emits the
    /// <see cref="MowerStateEvent"/>.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(InputGatherSystem))]
    [UpdateAfter(typeof(MowerDamageSystem))]
    [UpdateBefore(typeof(MowerMoveSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct MowerIdleSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<MowerSpawner>();
            state.RequireForUpdate<MowerIdle>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var spawner = SystemAPI.GetSingleton<MowerSpawner>();
            var intent = SystemAPI.GetSingleton<PlayerIntent>();

            var job = new MowerIdleJob
            {
                Move = intent.Move,
                IdleClipID = spawner.IdleClipID,
                TransitionDuration = spawner.TransitionDuration,
                DamageSlowDuration = spawner.DamageSlowDuration,
                MoveLookup = SystemAPI.GetComponentLookup<MowerMove>(false),
                DamagedLookup = SystemAPI.GetComponentLookup<MowerDamaged>(false),
                DeadLookup = SystemAPI.GetComponentLookup<MowerDead>(false),
                AnimationStateLookup = SystemAPI.GetComponentLookup<AnimationState>(true),
                AnimationTransitionLookup = SystemAPI.GetComponentLookup<AnimationTransition>(false),
                EventLookup = SystemAPI.GetBufferLookup<MowerStateEvent>(false)
            };

            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct MowerIdleJob : IJobEntity
        {
            public float2 Move;
            public int IdleClipID;
            public float TransitionDuration;
            public float DamageSlowDuration;

            public ComponentLookup<MowerMove> MoveLookup;
            public ComponentLookup<MowerDamaged> DamagedLookup;
            public ComponentLookup<MowerDead> DeadLookup;
            [ReadOnly] public ComponentLookup<AnimationState> AnimationStateLookup;
            public ComponentLookup<AnimationTransition> AnimationTransitionLookup;
            public BufferLookup<MowerStateEvent> EventLookup;

            void Execute(
                Entity entity,
                EnabledRefRW<MowerIdle> idle,
                ref LocalTransform transform,
                ref PhysicsVelocity velocity,
                ref MowerStateRequests requests,
                ref MowerStateData stateData)
            {
                velocity.Linear = float3.zero;
                velocity.Angular = float3.zero;

                if (requests.Death != 0)
                {
                    requests.Death = 0;
                    idle.ValueRW = false;
                    MoveLookup.SetComponentEnabled(entity, false);
                    DamagedLookup.SetComponentEnabled(entity, false);
                    DeadLookup.SetComponentEnabled(entity, true);
                    MowerStateUtilities.MarkEntered(ref stateData);
                    return;
                }

                if (requests.Damage != 0)
                {
                    requests.Damage = 0;
                    idle.ValueRW = false;
                    MoveLookup.SetComponentEnabled(entity, false);
                    DamagedLookup.SetComponentEnabled(entity, true);
                    DeadLookup.SetComponentEnabled(entity, false);
                    MowerStateUtilities.MarkEntered(ref stateData, DamageSlowDuration);
                    return;
                }

                if (math.lengthsq(Move) > 1e-8f)
                {
                    idle.ValueRW = false;
                    MoveLookup.SetComponentEnabled(entity, true);
                    DamagedLookup.SetComponentEnabled(entity, false);
                    DeadLookup.SetComponentEnabled(entity, false);
                    MowerStateUtilities.MarkEntered(ref stateData);
                    return;
                }

                if (stateData.JustEntered != 0)
                {
                    stateData.JustEntered = 0;
                    MowerStateUtilities.RequestClip(entity, IdleClipID, TransitionDuration,
                        AnimationStateLookup, AnimationTransitionLookup);
                    MowerStateUtilities.EmitStateEntered(entity, MowerState.Idle, EventLookup);
                }
            }
        }
    }
}
