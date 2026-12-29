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
    /// FixedStep. Runs only for the mower while <see cref="MowerDamaged"/> is enabled:
    /// moves at <see cref="MowerSpawner.DamageSlowMultiplier"/> speed for the damaged
    /// duration, still facing 8 directions and playing the move clip. A new damage request
    /// refreshes the timer and re-triggers the state entry point. When the timer expires it
    /// returns to Move (input held) or Idle.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(MowerMoveSystem))]
    [UpdateBefore(typeof(MowerDeadSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct MowerDamagedSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<MowerSpawner>();
            state.RequireForUpdate<MowerDamaged>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var spawner = SystemAPI.GetSingleton<MowerSpawner>();
            var intent = SystemAPI.GetSingleton<PlayerIntent>();

            var job = new MowerDamagedJob
            {
                Move = intent.Move,
                DeltaTime = SystemAPI.Time.DeltaTime,
                MoveClipID = spawner.MoveClipID,
                TransitionDuration = spawner.TransitionDuration,
                DamageSlowDuration = spawner.DamageSlowDuration,
                DamageSlowMultiplier = spawner.DamageSlowMultiplier,
                ModelRotationOffset = spawner.ModelRotationOffset,
                IdleLookup = SystemAPI.GetComponentLookup<MowerIdle>(false),
                MoveLookup = SystemAPI.GetComponentLookup<MowerMove>(false),
                DeadLookup = SystemAPI.GetComponentLookup<MowerDead>(false),
                AnimationStateLookup = SystemAPI.GetComponentLookup<AnimationState>(true),
                AnimationTransitionLookup = SystemAPI.GetComponentLookup<AnimationTransition>(false),
                EventLookup = SystemAPI.GetBufferLookup<MowerStateEvent>(false)
            };

            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct MowerDamagedJob : IJobEntity
        {
            public float2 Move;
            public float DeltaTime;
            public int MoveClipID;
            public float TransitionDuration;
            public float DamageSlowDuration;
            public float DamageSlowMultiplier;
            public quaternion ModelRotationOffset;

            public ComponentLookup<MowerIdle> IdleLookup;
            public ComponentLookup<MowerMove> MoveLookup;
            public ComponentLookup<MowerDead> DeadLookup;
            [ReadOnly] public ComponentLookup<AnimationState> AnimationStateLookup;
            public ComponentLookup<AnimationTransition> AnimationTransitionLookup;
            public BufferLookup<MowerStateEvent> EventLookup;

            void Execute(
                Entity entity,
                EnabledRefRW<MowerDamaged> damaged,
                ref LocalTransform transform,
                ref PhysicsVelocity velocity,
                ref MowerStateRequests requests,
                ref MowerStateData stateData,
                in MowerStats stats)
            {
                if (requests.Death != 0)
                {
                    requests.Death = 0;
                    velocity.Linear = float3.zero;
                    velocity.Angular = float3.zero;
                    damaged.ValueRW = false;
                    IdleLookup.SetComponentEnabled(entity, false);
                    MoveLookup.SetComponentEnabled(entity, false);
                    DeadLookup.SetComponentEnabled(entity, true);
                    MowerStateUtilities.MarkEntered(ref stateData);
                    return;
                }

                if (requests.Damage != 0)
                {
                    requests.Damage = 0;
                    // Refresh the timer and re-trigger the Damaged entry point on every hit.
                    stateData.DamagedRemaining = DamageSlowDuration;
                    stateData.JustEntered = 1;
                }

                if (stateData.JustEntered != 0)
                {
                    stateData.JustEntered = 0;
                    MowerStateUtilities.RequestClip(entity, MoveClipID, TransitionDuration,
                        AnimationStateLookup, AnimationTransitionLookup);
                    MowerStateUtilities.EmitStateEntered(entity, MowerState.Damaged, EventLookup);
                }

                stateData.DamagedRemaining -= DeltaTime;
                if (stateData.DamagedRemaining <= 0f)
                {
                    velocity.Linear = float3.zero;
                    velocity.Angular = float3.zero;
                    damaged.ValueRW = false;
                    DeadLookup.SetComponentEnabled(entity, false);
                    if (math.lengthsq(Move) > 1e-8f)
                    {
                        IdleLookup.SetComponentEnabled(entity, false);
                        MoveLookup.SetComponentEnabled(entity, true);
                    }
                    else
                    {
                        IdleLookup.SetComponentEnabled(entity, true);
                        MoveLookup.SetComponentEnabled(entity, false);
                    }
                    MowerStateUtilities.MarkEntered(ref stateData);
                    return;
                }

                if (math.lengthsq(Move) <= 1e-8f)
                {
                    velocity.Linear = float3.zero;
                    velocity.Angular = float3.zero;
                    return;
                }

                float2 direction2 = MowerStateUtilities.SnapTo8Directions(Move);
                MowerStateUtilities.ApplyFacing(ref transform, direction2, ModelRotationOffset);

                float3 direction = new float3(direction2.x, 0f, direction2.y);
                velocity.Linear = direction * (stats.MoveSpeed * DamageSlowMultiplier);
                velocity.Angular = float3.zero;
            }
        }
    }
}
