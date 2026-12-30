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
    /// (up to 10000 skinned instances), so only tufts inside the orthographic camera rectangle
    /// are sampled, and they are sampled every other frame in parallel. Off-screen grass keeps
    /// its last rendered pose and costs no CPU time.
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(TransformSystemGroup))]
    public partial struct AnimationPlayerSystem : ISystem
    {
        const float CameraMargin = 3f;
        const int GrassAnimationStride = 2;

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

            // Conservative XZ footprint of the angled orthographic camera with a safety margin.
            // Before the first CameraSystem update the singleton is default (zoom 0), so treat
            // that as "everything visible" for one frame to avoid leaving nearby grass in bind pose.
            float2 cameraCenter = default;
            float2 cameraHalfExtents = new float2(float.MaxValue, float.MaxValue);
            if (SystemAPI.TryGetSingleton<CameraRigState>(out var camera) && camera.Zoom > 0f)
            {
                float aspect = UnityEngine.Screen.height > 0
                    ? (float)UnityEngine.Screen.width / UnityEngine.Screen.height
                    : 16f / 9f;
                float pitchRad = math.radians(FieldSettings.CameraPitchDegrees);
                float sinPitch = math.max(math.sin(pitchRad), 0.1f);
                float tanPitch = math.max(math.tan(pitchRad), 0.1f);
                // Orthographic camera is offset backwards along -Z; the ground point it looks at
                // is player position (CameraSystem centers the view there).
                cameraCenter = camera.Position.xz + new float2(0f, camera.Position.y / tanPitch);
                cameraHalfExtents = new float2(
                    camera.Zoom * aspect + CameraMargin,
                    camera.Zoom / sinPitch + CameraMargin);
            }

            var grassJob = new GrassAnimationJob
            {
                DeltaTime = deltaTime * GrassAnimationStride,
                CameraCenter = cameraCenter,
                CameraHalfExtents = cameraHalfExtents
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
        public float DeltaTime;
        public float2 CameraCenter;
        public float2 CameraHalfExtents;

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
            float2 delta = math.abs(position - CameraCenter);
            if (delta.x > CameraHalfExtents.x || delta.y > CameraHalfExtents.y)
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
