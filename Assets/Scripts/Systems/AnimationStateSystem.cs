using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace Systems
{
    // Turns gameplay signals into the active animation state.
    // State itself is stored in enableable tags (see AnimationStates.cs).
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(TransformClipAnimationSystem))]
    internal partial struct AnimationStateSystem : ISystem
    {
        private EntityQuery _query;

        public void OnCreate(ref SystemState state)
        {
            _query = SystemAPI.QueryBuilder()
                .WithAll<CClipAnimation, IdleState, RunState, DeathState, DeathRequest, PhysicsVelocity>()
                .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState)
                .Build();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new StateJob().ScheduleParallel(_query, state.Dependency);
        }

        [BurstCompile]
        private partial struct StateJob : IJobEntity
        {
            public void Execute(
                ref CClipAnimation animation,
                EnabledRefRW<IdleState> idle,
                EnabledRefRW<RunState> run,
                EnabledRefRW<DeathState> death,
                EnabledRefRW<DeathRequest> deathRequest,
                in PhysicsVelocity velocity)
            {
                byte target;
                if (deathRequest.ValueRO)
                    target = 2;
                else
                    target = math.lengthsq(velocity.Linear) > 0.0025f ? (byte)1 : (byte)0;

                idle.ValueRW = target == 0;
                run.ValueRW = target == 1;
                death.ValueRW = target == 2;

                if (target == animation.CurrentClip)
                    return;

                animation.PreviousClip = animation.CurrentClip;
                animation.PreviousTime = animation.Time;
                animation.CurrentClip = target;
                animation.Time = 0f;
                animation.Blend = 0f;
            }
        }
    }

    // Removes the entity once the non-looping death clip has finished.
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(TransformClipAnimationSystem))]
    internal partial struct DeathFinishSystem : ISystem
    {
        private EntityQuery _query;

        public void OnCreate(ref SystemState state)
        {
            _query = SystemAPI.QueryBuilder()
                .WithAll<DeathState, CClipAnimation>()
                .Build();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (_query.IsEmpty)
                return;

            EntityCommandBuffer ecb = new EntityCommandBuffer(Allocator.TempJob);
            state.Dependency = new FinishJob { Ecb = ecb.AsParallelWriter() }
                .ScheduleParallel(_query, state.Dependency);
            state.Dependency.Complete();
            ecb.Playback(state.EntityManager);
            ecb.Dispose();
        }

        [BurstCompile]
        private partial struct FinishJob : IJobEntity
        {
            public EntityCommandBuffer.ParallelWriter Ecb;

            public void Execute(Entity entity, in CClipAnimation animation)
            {
                if (!animation.Set.IsCreated)
                    return;

                ref ClipSetBlob set = ref animation.Set.Value;
                int index = math.clamp((int)animation.CurrentClip, 0, set.Clips.Length - 1);
                ref ClipAnimationBlob clip = ref set.Clips[index];
                if (clip.Loop == 1)
                    return;

                if (animation.Time >= clip.Duration - 0.001f)
                    Ecb.DestroyEntity(0, entity);
            }
        }
    }
}
