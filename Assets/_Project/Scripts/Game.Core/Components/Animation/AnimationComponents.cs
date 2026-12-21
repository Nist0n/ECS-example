using Latios.Kinemation;
using Unity.Burst;
using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Reference to the baked skeleton clip set for an animated entity.
    /// Added by <c>AnimationClipsAuthoring</c> during baking.
    /// </summary>
    public struct AnimationClipsHolder : IComponentData
    {
        public BlobAssetReference<SkeletonClipSetBlob> AnimationsReference;
    }

    /// <summary>
    /// Current playback state of an animated entity.
    /// </summary>
    public struct AnimationState : IComponentData
    {
        public int CurrentClipID;
        public float Time;
        public float Speed;
    }

    /// <summary>
    /// In-progress inertial blend between two clips. One-shot flags are stored as bytes
    /// so the component stays blittable for Burst jobs.
    /// </summary>
    public struct AnimationTransition : IComponentData
    {
        public int TargetClipID;
        public float TargetTime;

        public float Duration;
        public float Elapsed;

        public byte Active;
        public byte NeedsStart;
    }

    public struct TransitionInfo
    {
        public int TargetClipID;
        public float TargetTime;
        public float Duration;
    }

    [BurstCompile]
    public static class AnimationUtilities
    {
        /// <summary>
        /// Requests a smooth transition to another clip. Safe to call every frame; duplicate
        /// requests for the already-active or current clip are ignored.
        /// </summary>
        [BurstCompile]
        public static void StartAnimationTransition(in TransitionInfo transitionInfo, in AnimationState currentState, ref AnimationTransition transition)
        {
            if ((transition.Active == 0) && (transitionInfo.TargetClipID == currentState.CurrentClipID))
            {
                return;
            }

            if ((transition.Active == 1) && (transitionInfo.TargetClipID == transition.TargetClipID))
            {
                return;
            }

            transition.Active = 1;
            transition.NeedsStart = 1;
            transition.Elapsed = 0;

            transition.Duration = transitionInfo.Duration;
            transition.TargetClipID = transitionInfo.TargetClipID;
            transition.TargetTime = transitionInfo.TargetTime;
        }
    }
}
