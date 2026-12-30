using Game.Core.Components;
using Latios.Kinemation;
using Latios.Transforms;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// Samples animation clips for exposed Kinemation skeletons (generic rigs, i.e. Animator
    /// with a transform hierarchy). Such rigs are baked as an exposed skeleton: a
    /// <see cref="BoneReference"/> buffer on the skeleton root plus child bone entities whose
    /// <see cref="BoneIndex"/> matches the clip bone order (breadth-first, SMR children excluded).
    /// Kinemation only samples <see cref="OptimizedSkeletonAspect"/> itself, so this system
    /// samples the same clip blob into local transforms and writes them to the bone entities'
    /// <see cref="LocalTransform"/>. Runs before TransformSystemGroup so bone LocalToWorld
    /// (and therefore skinning) use the new pose in the same frame.
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(TransformSystemGroup))]
    public partial struct ExposedSkeletonAnimationSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<AnimationClipsHolder>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new ExposedSkeletonAnimationJob
            {
                DeltaTime = SystemAPI.Time.DeltaTime,
                LocalTransformLookup = SystemAPI.GetComponentLookup<LocalTransform>(false)
            };
            state.Dependency = job.Schedule(state.Dependency);
        }
    }

    [BurstCompile]
    [WithNone(typeof(OptimizedSkeletonState))]
    public partial struct ExposedSkeletonAnimationJob : IJobEntity
    {
        public float DeltaTime;
        [NativeDisableParallelForRestriction] public ComponentLookup<LocalTransform> LocalTransformLookup;

        void Execute(
            in AnimationClipsHolder animationClips,
            ref AnimationState animationState,
            ref AnimationTransition transition,
            DynamicBuffer<BoneReference> bones)
        {
            if (!animationClips.AnimationsReference.IsCreated)
                return;

            ref var clipSet = ref animationClips.AnimationsReference.Value;
            if (clipSet.clips.Length == 0 || bones.Length == 0)
                return;

            // Bone 0 is the skeleton root entity itself; keep its gameplay/spawn transform.
            int boneCount = math.min((int)clipSet.boneCount, bones.Length);
            if (boneCount <= 1)
                return;

            float speed = animationState.Speed;
            var pose = new NativeArray<TransformQvvs>(boneCount, Allocator.Temp);

            if (transition.Active == 0)
            {
                int currentId = math.clamp(animationState.CurrentClipID, 0, clipSet.clips.Length - 1);
                ref var clip = ref clipSet.clips[currentId];

                animationState.Time += DeltaTime * speed;
                clip.SamplePose(ref pose, clip.LoopToClipTime(animationState.Time));

                ApplyPose(bones, pose, boneCount);
            }
            else
            {
                int currentId = math.clamp(animationState.CurrentClipID, 0, clipSet.clips.Length - 1);
                int targetId = math.clamp(transition.TargetClipID, 0, clipSet.clips.Length - 1);
                ref var currentClip = ref clipSet.clips[currentId];
                ref var targetClip = ref clipSet.clips[targetId];

                var targetPose = new NativeArray<TransformQvvs>(boneCount, Allocator.Temp);
                currentClip.SamplePose(ref pose, currentClip.LoopToClipTime(animationState.Time));

                transition.NeedsStart = 0;
                transition.TargetTime += DeltaTime * speed;
                targetClip.SamplePose(ref targetPose, targetClip.LoopToClipTime(transition.TargetTime));

                transition.Elapsed += DeltaTime;
                float duration = math.max(transition.Duration, 1e-5f);
                float alpha = math.saturate(transition.Elapsed / duration);

                for (int i = 0; i < boneCount; i++)
                {
                    var a = pose[i];
                    var b = targetPose[i];
                    pose[i] = new TransformQvvs(
                        math.lerp(a.position, b.position, alpha),
                        math.slerp(a.rotation, b.rotation, alpha),
                        math.lerp(a.scale, b.scale, alpha),
                        math.lerp(a.stretch, b.stretch, alpha));
                }

                ApplyPose(bones, pose, boneCount);
                targetPose.Dispose();

                if (transition.Elapsed >= transition.Duration)
                {
                    animationState.CurrentClipID = transition.TargetClipID;
                    animationState.Time = transition.TargetTime;
                    transition.Active = 0;
                    transition.NeedsStart = 0;
                }
            }

            pose.Dispose();
        }

        void ApplyPose(DynamicBuffer<BoneReference> bones, NativeArray<TransformQvvs> pose, int boneCount)
        {
            for (int i = 1; i < boneCount; i++)
            {
                var boneEntity = bones[i].bone;
                if (!LocalTransformLookup.HasComponent(boneEntity))
                    continue;

                var p = pose[i];
                var localTransform = LocalTransformLookup[boneEntity];
                localTransform.Position = p.position;
                localTransform.Rotation = p.rotation;
                localTransform.Scale = p.scale;
                LocalTransformLookup[boneEntity] = localTransform;
            }
        }
    }
}
