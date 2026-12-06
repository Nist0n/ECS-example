using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Authoring
{
    // Generic animation authoring for a Transform hierarchy.
    // Clips order: [0] Idle, [1] Run, [2] Death (or any order you prefer, states reference indices).
    // No Avatar / SkinnedMeshRenderer required.
    public class TransformClipAnimationAuthoring : MonoBehaviour
    {
        public AnimationClip[] Clips;
        [Range(1, 120)] public int SampleRate = 30;

        public class TransformClipAnimationBaker : Baker<TransformClipAnimationAuthoring>
        {
            public override void Bake(TransformClipAnimationAuthoring authoring)
            {
#if UNITY_EDITOR
                if (authoring.Clips == null || authoring.Clips.Length == 0)
                    return;

                Entity root = GetEntity(authoring.gameObject, TransformUsageFlags.Dynamic);

                // One shared bone list for every clip so indices always match.
                var paths = new List<string>();
                foreach (AnimationClip clip in authoring.Clips)
                {
                    if (clip == null) continue;
                    foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (binding.type != typeof(Transform)) continue;
                        if (!binding.propertyName.StartsWith("localEulerAnglesRaw.") &&
                            !binding.propertyName.StartsWith("m_LocalPosition.") &&
                            !binding.propertyName.StartsWith("m_LocalRotation.")) continue;
                        if (!paths.Contains(binding.path)) paths.Add(binding.path);
                    }
                }

                int sampleRate = math.max(1, authoring.SampleRate);
                var builder = new BlobBuilder(Allocator.Temp);
                ref Systems.ClipSetBlob set = ref builder.ConstructRoot<Systems.ClipSetBlob>();
                BlobBuilderArray<Systems.ClipAnimationBlob> clipBlobs =
                    builder.Allocate(ref set.Clips, authoring.Clips.Length);

                for (int c = 0; c < authoring.Clips.Length; c++)
                {
                    AnimationClip clip = authoring.Clips[c];
                    EditorCurveBinding[] bindings = clip != null
                        ? AnimationUtility.GetCurveBindings(clip)
                        : new EditorCurveBinding[0];

                    int frameCount = clip != null
                        ? math.max(2, Mathf.CeilToInt(clip.length * sampleRate) + 1)
                        : 2;
                    float duration = (frameCount - 1) / (float)sampleRate;

                    ref Systems.ClipAnimationBlob clipBlob = ref clipBlobs[c];
                    clipBlob.Duration = duration;
                    clipBlob.SampleRate = sampleRate;
                    clipBlob.Loop = (byte)(clip != null &&
                                           (clip.wrapMode == WrapMode.Loop ||
                                            clip.wrapMode == WrapMode.PingPong) ? 1 : 0);
                    BlobBuilderArray<Systems.ClipBoneBlob> bones =
                        builder.Allocate(ref clipBlob.Bones, paths.Count);

                    for (int i = 0; i < paths.Count; i++)
                    {
                        string path = paths[i];
                        Transform target = string.IsNullOrEmpty(path)
                            ? authoring.transform
                            : authoring.transform.Find(path);

                        AnimationCurve px = null, py = null, pz = null;
                        AnimationCurve rx = null, ry = null, rz = null;
                        AnimationCurve qx = null, qy = null, qz = null, qw = null;
                        foreach (EditorCurveBinding binding in bindings)
                        {
                            if (binding.path != path || binding.type != typeof(Transform)) continue;
                            AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, binding);
                            switch (binding.propertyName)
                            {
                                case "m_LocalPosition.x": px = curve; break;
                                case "m_LocalPosition.y": py = curve; break;
                                case "m_LocalPosition.z": pz = curve; break;
                                case "localEulerAnglesRaw.x": rx = curve; break;
                                case "localEulerAnglesRaw.y": ry = curve; break;
                                case "localEulerAnglesRaw.z": rz = curve; break;
                                case "m_LocalRotation.x": qx = curve; break;
                                case "m_LocalRotation.y": qy = curve; break;
                                case "m_LocalRotation.z": qz = curve; break;
                                case "m_LocalRotation.w": qw = curve; break;
                            }
                        }

                        Vector3 restPosition = target ? target.localPosition : Vector3.zero;
                        Vector3 restEuler = target ? target.localEulerAngles : Vector3.zero;
                        Quaternion restRotation = target ? target.localRotation : Quaternion.identity;
                        BlobBuilderArray<Systems.ClipBoneSample> samples =
                            builder.Allocate(ref bones[i].Samples, frameCount);

                        for (int f = 0; f < frameCount; f++)
                        {
                            float t = f / (float)sampleRate;
                            Vector3 position = new Vector3(
                                px != null ? px.Evaluate(t) : restPosition.x,
                                py != null ? py.Evaluate(t) : restPosition.y,
                                pz != null ? pz.Evaluate(t) : restPosition.z);
                            Quaternion rotation;
                            if (qw != null || qx != null || qy != null || qz != null)
                            {
                                rotation = new Quaternion(
                                    qx != null ? qx.Evaluate(t) : restRotation.x,
                                    qy != null ? qy.Evaluate(t) : restRotation.y,
                                    qz != null ? qz.Evaluate(t) : restRotation.z,
                                    qw != null ? qw.Evaluate(t) : restRotation.w);
                                rotation.Normalize();
                            }
                            else
                            {
                                Vector3 euler = new Vector3(
                                    rx != null ? rx.Evaluate(t) : restEuler.x,
                                    ry != null ? ry.Evaluate(t) : restEuler.y,
                                    rz != null ? rz.Evaluate(t) : restEuler.z);
                                rotation = Quaternion.Euler(euler);
                            }
                            samples[f] = new Systems.ClipBoneSample
                            {
                                Position = new float3(position.x, position.y, position.z),
                                Rotation = new quaternion(rotation.x, rotation.y, rotation.z, rotation.w),
                            };
                        }
                    }
                }

                BlobAssetReference<Systems.ClipSetBlob> blobRef =
                    builder.CreateBlobAssetReference<Systems.ClipSetBlob>(Allocator.Persistent);
                builder.Dispose();

                DynamicBuffer<Systems.CClipBone> boneBuffer = AddBuffer<Systems.CClipBone>(root);
                foreach (string path in paths)
                {
                    Transform target = string.IsNullOrEmpty(path)
                        ? authoring.transform
                        : authoring.transform.Find(path);
                    boneBuffer.Add(new Systems.CClipBone
                    {
                        Entity = target
                            ? GetEntity(target.gameObject, TransformUsageFlags.Dynamic)
                            : Entity.Null,
                    });
                }

                AddComponent(root, new Systems.CClipAnimation
                {
                    Set = blobRef,
                    CurrentClip = 0,
                    PreviousClip = 0,
                    Time = 0f,
                    PreviousTime = 0f,
                    Blend = 1f,
                    FadeSpeed = 8f,
                    Speed = 1f,
                });

                AddComponent<Systems.IdleState>(root);
                AddComponent<Systems.RunState>(root);
                AddComponent<Systems.DeathState>(root);
                AddComponent<Systems.DeathRequest>(root);
                SetComponentEnabled<Systems.RunState>(root, false);
                SetComponentEnabled<Systems.DeathState>(root, false);
                SetComponentEnabled<Systems.DeathRequest>(root, false);
#endif
            }
        }
    }
}
