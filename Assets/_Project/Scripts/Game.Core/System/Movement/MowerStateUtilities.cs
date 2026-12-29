using Game.Core.Components;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// Shared Burst-friendly helpers for the mower state machine: 8-direction facing,
    /// animation requests and entry events. State transitions are performed in each state
    /// job: own state disabled via EnabledRefRW, target/sub-state tags toggled via lookups.
    /// </summary>
    [BurstCompile]
    public static class MowerStateUtilities
    {
        [BurstCompile]
        public static float2 SnapTo8Directions(float2 move)
        {
            float lengthSq = math.lengthsq(move);
            if (lengthSq <= 1e-8f)
                return float2.zero;

            // atan2(y, x) with x=Move.x, y=Move.y (XZ plane), snapped to 45-degree steps.
            float angle = math.atan2(move.y, move.x);
            const float step = math.PI * 0.25f;
            float snapped = math.round(angle / step) * step;
            return new float2(math.cos(snapped), math.sin(snapped));
        }

        [BurstCompile]
        public static void RequestClip(
            Entity entity,
            int clipId,
            float duration,
            ComponentLookup<AnimationState> animationStates,
            ComponentLookup<AnimationTransition> transitions)
        {
            if (!animationStates.TryGetComponent(entity, out var animationState))
                return;
            if (!transitions.TryGetComponent(entity, out var transition))
                return;

            var info = new TransitionInfo
            {
                TargetClipID = clipId,
                TargetTime = 0f,
                Duration = duration
            };
            AnimationUtilities.StartAnimationTransition(info, animationState, ref transition);
            transitions[entity] = transition;
        }

        [BurstCompile]
        public static void EmitStateEntered(
            Entity entity,
            MowerState mowerState,
            BufferLookup<MowerStateEvent> events)
        {
            if (!events.TryGetBuffer(entity, out var buffer))
                return;

            buffer.Add(new MowerStateEvent { State = mowerState });
        }

        [BurstCompile]
        public static void ApplyFacing(
            ref LocalTransform transform,
            float2 snappedDirection,
            quaternion visualRotationOffset)
        {
            if (math.lengthsq(snappedDirection) <= 1e-8f)
                return;

            float3 dir = new float3(snappedDirection.x, 0f, snappedDirection.y);
            quaternion facing = quaternion.LookRotationSafe(dir, math.up());
            transform.Rotation = math.mul(facing, visualRotationOffset);
        }

        [BurstCompile]
        public static void MarkEntered(ref MowerStateData data, float damagedRemaining = 0f)
        {
            data.JustEntered = 1;
            data.DamagedRemaining = damagedRemaining;
        }
    }
}
