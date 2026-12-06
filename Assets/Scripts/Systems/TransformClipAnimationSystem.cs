using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Systems
{
    public struct CClipBone : IBufferElementData
    {
        public Entity Entity;
    }

    public struct ClipBoneSample
    {
        public float3 Position;
        public quaternion Rotation;
    }

    public struct ClipBoneBlob
    {
        public BlobArray<ClipBoneSample> Samples;
    }

    public struct ClipAnimationBlob
    {
        public float Duration;
        public int SampleRate;
        public byte Loop;
        public BlobArray<ClipBoneBlob> Bones;
    }

    public struct ClipSetBlob
    {
        public BlobArray<ClipAnimationBlob> Clips;
    }

    public struct CClipAnimation : IComponentData
    {
        public BlobAssetReference<ClipSetBlob> Set;
        public byte CurrentClip;
        public byte PreviousClip;
        public float Time;
        public float PreviousTime;
        public float Blend;      // 0..1, 1 = only current clip
        public float FadeSpeed;  // 1 / crossfade duration
        public float Speed;
    }

    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(UnitMoverSystem))]
    [BurstCompile]
    public partial struct TransformClipAnimationSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            // Bone lookups write LocalTransform; finish jobs that still use it first.
            state.Dependency.Complete();

            float deltaTime = SystemAPI.Time.DeltaTime;
            ComponentLookup<LocalTransform> transformLookup =
                SystemAPI.GetComponentLookup<LocalTransform>(false);

            foreach (var (animation, bones) in
                     SystemAPI.Query<RefRW<CClipAnimation>, DynamicBuffer<CClipBone>>())
            {
                ref CClipAnimation anim = ref animation.ValueRW;
                if (!anim.Set.IsCreated || anim.Set.Value.Clips.Length == 0)
                    continue;

                ref ClipSetBlob set = ref anim.Set.Value;
                int clipCount = set.Clips.Length;
                int current = math.clamp((int)anim.CurrentClip, 0, clipCount - 1);
                ref ClipAnimationBlob clip = ref set.Clips[current];

                int rate = math.max(clip.SampleRate, 1);
                float duration = math.max(clip.Duration, 1f / rate);
                anim.Time += deltaTime * anim.Speed;
                if (clip.Loop == 1)
                    anim.Time = math.fmod(anim.Time, duration);
                else
                    anim.Time = math.min(anim.Time, duration);
                if (anim.Time < 0f) anim.Time = 0f;

                anim.Blend = math.min(1f, anim.Blend + deltaTime * anim.FadeSpeed);

                bool fading = anim.Blend < 1f && anim.Set.IsCreated;
                int previous = math.clamp((int)anim.PreviousClip, 0, clipCount - 1);
                ref ClipAnimationBlob previousClip = ref set.Clips[previous];

                int boneCount = math.min(bones.Length, clip.Bones.Length);
                for (int i = 0; i < boneCount; i++)
                {
                    Entity bone = bones[i].Entity;
                    if (bone == Entity.Null || !transformLookup.HasComponent(bone))
                        continue;

                    ref BlobArray<ClipBoneSample> samples = ref clip.Bones[i].Samples;
                    ClipBoneSample result = Sample(ref samples, anim.Time, rate, clip.Loop);

                    if (fading && i < previousClip.Bones.Length)
                    {
                        ref BlobArray<ClipBoneSample> previousSamples =
                            ref previousClip.Bones[i].Samples;
                        int previousRate = math.max(previousClip.SampleRate, 1);
                        ClipBoneSample old = Sample(ref previousSamples, anim.PreviousTime,
                            previousRate, previousClip.Loop);
                        result.Position = math.lerp(old.Position, result.Position, anim.Blend);
                        result.Rotation = math.slerp(old.Rotation, result.Rotation, anim.Blend);
                    }

                    LocalTransform transform = transformLookup[bone];
                    transform.Position = result.Position;
                    transform.Rotation = result.Rotation;
                    transformLookup[bone] = transform;
                }
            }
        }

        private static ClipBoneSample Sample(
            ref BlobArray<ClipBoneSample> samples, float time, int rate, byte loop)
        {
            int length = samples.Length;
            if (length == 0)
                return default;

            float samplePos = time * rate;
            int i0 = (int)math.floor(samplePos);
            float t = samplePos - i0;

            if (loop == 0 && i0 >= length - 1)
                return samples[length - 1];

            i0 = i0 % length;
            if (i0 < 0) i0 += length;
            int i1 = i0 + 1 >= length ? (loop == 1 ? 0 : i0) : i0 + 1;

            ClipBoneSample a = samples[i0];
            ClipBoneSample b = samples[i1];
            return new ClipBoneSample
            {
                Position = math.lerp(a.Position, b.Position, t),
                Rotation = math.slerp(a.Rotation, b.Rotation, t),
            };
        }
    }
}
