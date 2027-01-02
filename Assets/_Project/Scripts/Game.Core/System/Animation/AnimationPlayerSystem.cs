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
    /// Non-grass entities (mower, rocks) animate every frame. Grass is the dominant population
    /// (tens of thousands of skinned instances), so only tufts inside the perspective camera's
    /// ground footprint (<see cref="CameraViewState"/>) are sampled, and they are sampled every
    /// other frame in parallel. Off-screen grass keeps its last rendered pose and costs no CPU.
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(TransformSystemGroup))]
    public partial struct AnimationPlayerSystem : ISystem
    {
        // Grass skeletons are full rigs, and Kinemation recomputes their bounds whenever their
        // bone buffers change. Sampling visible grass every fourth frame (15 Hz at 60 fps) keeps
        // the sway smooth enough while cutting the skeleton-bounds and skinning update cost 2.7x
        // compared to sampling every frame.
        const int GrassAnimationStride = 4;

        int m_Frame;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<AnimationClipsHolder>();
        }

        public void OnUpdate(ref SystemState state)
        {
            m_Frame++;
            float deltaTime = SystemAPI.Time.DeltaTime;

            // Always animate the mower, rocks and any other non-grass optimized entity.
            var nonGrassJob = new NonGrassAnimationJob { DeltaTime = deltaTime };
            state.Dependency = nonGrassJob.Schedule(state.Dependency);

            if ((m_Frame % GrassAnimationStride) != 0)
                return;

            // Ground footprint of the perspective camera. Before the first CameraSystem update the
            // singleton is invalid, which makes Contains() treat everything as visible for a frame
            // so nearby grass does not stay in bind pose.
            CameraViewState cameraView = default;
            if (SystemAPI.TryGetSingleton<CameraViewState>(out var view))
                cameraView = view;

            var grassJob = new GrassAnimationJob
            {
                DeltaTime = deltaTime * GrassAnimationStride,
                CameraView = cameraView
            };
            state.Dependency = grassJob.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile]
    [WithNone(typeof(Grass))]
    public partial struct NonGrassAnimationJob : IJobEntity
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
            AnimationPlayerUtilities.Sample(
                animationClips, ref animationState, ref transition, in localToWorld,
                hierarchy, skeletonState, boneTransforms, inertialBlendStates,
                dependentSkinnedMeshes, DeltaTime);
        }
    }

    [BurstCompile]
    [WithAll(typeof(Grass))]
    public partial struct GrassAnimationJob : IJobEntity
    {
        const float CameraMargin = 3f;

        public float DeltaTime;
        public CameraViewState CameraView;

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
            // Skip off-screen grass completely: it keeps its last pose and costs no CPU.
            float2 position = localToWorld.Value.c3.xz;
            if (!CameraViewMath.Contains(CameraView, position, CameraMargin))
                return;

            AnimationPlayerUtilities.Sample(
                animationClips, ref animationState, ref transition, in localToWorld,
                hierarchy, skeletonState, boneTransforms, inertialBlendStates,
                dependentSkinnedMeshes, DeltaTime);
        }
    }

    static class AnimationPlayerUtilities
    {
        public static void Sample(
            in AnimationClipsHolder animationClips,
            ref AnimationState animationState,
            ref AnimationTransition transition,
            in LocalToWorld localToWorld,
            RefRO<OptimizedSkeletonHierarchyBlobReference> hierarchy,
            RefRW<OptimizedSkeletonState> skeletonState,
            DynamicBuffer<OptimizedBoneTransform> boneTransforms,
            DynamicBuffer<OptimizedBoneInertialBlendState> inertialBlendStates,
            DynamicBuffer<DependentSkinnedMesh> dependentSkinnedMeshes,
            float deltaTime)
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

                animationState.Time += deltaTime * animationState.Speed;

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

                skeleton.StartNewInertialBlend(deltaTime, transition.Duration);

                transition.NeedsStart = 0;
            }

            transition.TargetTime += deltaTime * animationState.Speed;

            int targetId = math.clamp(transition.TargetClipID, 0, clipSet.clips.Length - 1);
            ref var targetClip = ref clipSet.clips[targetId];

            float targetClipTime = targetClip.LoopToClipTime(transition.TargetTime);

            targetClip.SamplePose(ref skeleton, targetClipTime, 1f);

            transition.Elapsed += deltaTime;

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
