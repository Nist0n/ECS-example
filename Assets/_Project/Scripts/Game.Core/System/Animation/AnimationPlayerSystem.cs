using Game.Core.Components;
using Latios.Kinemation;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// Samples the current (or transitioning) Kinemation clip every frame and writes the
    /// resulting optimized skeleton pose. Runs in Simulation after Unity transforms have
    /// updated LocalToWorld, so newly spawned/moved prefabs animate with the current pose.
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(TransformSystemGroup))]
    public partial struct AnimationPlayerSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<AnimationClipsHolder>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new AnimationPlayerJob
            {
                DeltaTime = SystemAPI.Time.DeltaTime
            };
            state.Dependency = job.Schedule(state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct AnimationPlayerJob : IJobEntity
    {
        public float DeltaTime;

        [BurstCompile]
        public void Execute(
            in AnimationClipsHolder animationClips,
            ref AnimationState animationState,
            ref AnimationTransition transition,
            in LocalToWorld localToWorld,
            RefRO<OptimizedSkeletonHierarchyBlobReference> hierarchy,
            RefRW<OptimizedSkeletonState> skeletonState,
            DynamicBuffer<OptimizedBoneTransform> boneTransforms,
            DynamicBuffer<OptimizedBoneInertialBlendState> inertialBlendStates,
            DynamicBuffer<DependentSkinnedMesh> dependentSkinnedMeshes)
        {
            var skeleton = new OptimizedSkeletonAspect(
                localToWorld,
                hierarchy,
                skeletonState,
                ref boneTransforms,
                ref inertialBlendStates,
                dependentSkinnedMeshes
            );

            if (!animationClips.AnimationsReference.IsCreated)
                return;

            ref var clipSet = ref animationClips.AnimationsReference.Value;
            if (clipSet.clips.Length == 0)
                return;

            if (transition.Active == 0)
            {
                int currentId = math.clamp(animationState.CurrentClipID, 0, clipSet.clips.Length - 1);
                ref var clip = ref clipSet.clips[currentId];

                animationState.Time += DeltaTime * animationState.Speed;

                float clipTime = clip.LoopToClipTime(animationState.Time);

                clip.SamplePose(ref skeleton, clipTime, 1f);

                skeleton.EndSamplingAndSync();
                return;
            }

            if (transition.NeedsStart == 1)
            {
                int currentId = math.clamp(animationState.CurrentClipID, 0, clipSet.clips.Length - 1);
                ref var currentClip = ref clipSet.clips[currentId];

                currentClip.SamplePose(ref skeleton, animationState.Time, 1f);

                skeleton.StartNewInertialBlend(DeltaTime, transition.Duration);

                transition.NeedsStart = 0;
            }

            transition.TargetTime += DeltaTime * animationState.Speed;

            int targetId = math.clamp(transition.TargetClipID, 0, clipSet.clips.Length - 1);
            ref var targetClip = ref clipSet.clips[targetId];

            float targetClipTime = targetClip.LoopToClipTime(transition.TargetTime);

            targetClip.SamplePose(ref skeleton, targetClipTime, 1f);

            transition.Elapsed += DeltaTime;

            skeleton.InertialBlend(transition.Elapsed);

            skeleton.EndSamplingAndSync();

            if (transition.Elapsed >= transition.Duration)
            {
                animationState.CurrentClipID = transition.TargetClipID;
                animationState.Time = transition.TargetTime;
                transition.Active = 0;
                transition.NeedsStart = 0;
            }
        }
    }
}
