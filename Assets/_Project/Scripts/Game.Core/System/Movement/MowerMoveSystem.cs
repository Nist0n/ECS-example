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
    /// FixedStep. Runs only for the mower while <see cref="MowerMove"/> is enabled.
    /// Faces one of 8 directions, writes PhysicsVelocity from MowerStats.MoveSpeed and handles
    /// damage/death requests and the return to Idle when input stops.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(MowerIdleSystem))]
    [UpdateBefore(typeof(MowerDamagedSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct MowerMoveSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<MowerSpawner>();
            state.RequireForUpdate<MowerMove>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var spawner = SystemAPI.GetSingleton<MowerSpawner>();
            var intent = SystemAPI.GetSingleton<PlayerIntent>();

            var job = new MowerMoveJob
            {
                Move = intent.Move,
                MoveClipID = spawner.MoveClipID,
                TransitionDuration = spawner.TransitionDuration,
                DamageSlowDuration = spawner.DamageSlowDuration,
                ModelRotationOffset = spawner.ModelRotationOffset,
                IdleLookup = SystemAPI.GetComponentLookup<MowerIdle>(false),
                DamagedLookup = SystemAPI.GetComponentLookup<MowerDamaged>(false),
                DeadLookup = SystemAPI.GetComponentLookup<MowerDead>(false),
                AnimationStateLookup = SystemAPI.GetComponentLookup<AnimationState>(true),
                AnimationTransitionLookup = SystemAPI.GetComponentLookup<AnimationTransition>(false),
                EventLookup = SystemAPI.GetBufferLookup<MowerStateEvent>(false)
            };

            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct MowerMoveJob : IJobEntity
        {
            public float2 Move;
            public int MoveClipID;
            public float TransitionDuration;
            public float DamageSlowDuration;
            public quaternion ModelRotationOffset;

            public ComponentLookup<MowerIdle> IdleLookup;
            public ComponentLookup<MowerDamaged> DamagedLookup;
            public ComponentLookup<MowerDead> DeadLookup;
            [ReadOnly] public ComponentLookup<AnimationState> AnimationStateLookup;
            public ComponentLookup<AnimationTransition> AnimationTransitionLookup;
            public BufferLookup<MowerStateEvent> EventLookup;

            void Execute(
                Entity entity,
                EnabledRefRW<MowerMove> move,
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
                    move.ValueRW = false;
                    IdleLookup.SetComponentEnabled(entity, false);
                    DamagedLookup.SetComponentEnabled(entity, false);
                    DeadLookup.SetComponentEnabled(entity, true);
                    MowerStateUtilities.MarkEntered(ref stateData);
                    return;
                }

                if (requests.Damage != 0)
                {
                    requests.Damage = 0;
                    move.ValueRW = false;
                    IdleLookup.SetComponentEnabled(entity, false);
                    DamagedLookup.SetComponentEnabled(entity, true);
                    DeadLookup.SetComponentEnabled(entity, false);
                    MowerStateUtilities.MarkEntered(ref stateData, DamageSlowDuration);
                    return;
                }

                if (math.lengthsq(Move) <= 1e-8f)
                {
                    velocity.Linear = float3.zero;
                    velocity.Angular = float3.zero;
                    move.ValueRW = false;
                    IdleLookup.SetComponentEnabled(entity, true);
                    DamagedLookup.SetComponentEnabled(entity, false);
                    DeadLookup.SetComponentEnabled(entity, false);
                    MowerStateUtilities.MarkEntered(ref stateData);
                    return;
                }

                if (stateData.JustEntered != 0)
                {
                    stateData.JustEntered = 0;
                    MowerStateUtilities.RequestClip(entity, MoveClipID, TransitionDuration,
                        AnimationStateLookup, AnimationTransitionLookup);
                    MowerStateUtilities.EmitStateEntered(entity, MowerState.Move, EventLookup);
                }

                // 8-direction facing; movement uses the same snapped direction.
                float2 direction2 = MowerStateUtilities.SnapTo8Directions(Move);
                MowerStateUtilities.ApplyFacing(ref transform, direction2, ModelRotationOffset);

                float3 direction = new float3(direction2.x, 0f, direction2.y);
                velocity.Linear = direction * stats.MoveSpeed;
                velocity.Angular = float3.zero;
            }
        }
    }
}
