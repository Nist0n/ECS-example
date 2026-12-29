using Game.Core.Components;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Put this component on a GameObject in the Field subscene and assign the mower prefab
    /// (e.g. Grasscutter). The baker converts the reference and tuning into the
    /// <see cref="MowerSpawner"/> singleton consumed by <c>MowerSpawnSystem</c>.
    /// </summary>
    public class MowerSpawnerAuthoring : MonoBehaviour
    {
        [Tooltip("Mower prefab spawned at the start of the run (e.g. Grasscutter).")]
        public GameObject prefab;

        [Tooltip("World position where the mower is spawned.")]
        public Vector3 spawnPosition = new Vector3(0f, 0f, 0f);

        [Tooltip("Initial yaw of the mower in degrees.")]
        public float spawnYawDegrees = 0f;

        [Header("Movement")]
        [Min(0f)] public float moveSpeed = 8f;
        [Min(0f)] public float dashCooldown = 2f;
        [Min(0f)] public float dashSpeed = 20f;
        [Min(0f)] public float dashTime = 0.2f;

        [Header("Damage / death")]
        [Min(1f)] public float maxHealth = 100f;
        [Range(0f, 1f)] public float damageSlowMultiplier = 0.5f;
        [Min(0f)] public float damageSlowDuration = 1f;

        [Header("Animation")]
        [Tooltip("Clip index (AnimationClipsAuthoring list order on the prefab) for idle.")]
        [Min(0)] public int idleClipId = 0;

        [Tooltip("Clip index (AnimationClipsAuthoring list order on the prefab) for moving.")]
        [Min(0)] public int moveClipId = 1;

        [Tooltip("Blend duration in seconds between idle and move animation clips.")]
        [Min(0f)] public float transitionDuration = 0.15f;

        [Tooltip("Uniform scale applied to the spawned mower root (shrinks/grows the visual model and its blade zone).")]
        [Min(0.001f)] public float visualScale = 0.4f;

        [Tooltip("Euler rotation (degrees) applied to the prefab root to correct its visual orientation: +Z forward, +Y up. For this Kart model (front along -X) use (0, 90, 0).")]
        public Vector3 visualRotationOffsetEuler = new Vector3(0f, 90f, 0f);

        [Header("Physics")]
        [Tooltip("Box collider size of the dynamic mower body.")]
        public Vector3 colliderSize = new Vector3(1f, 1f, 1f);

        public class MowerSpawnerBaker : Baker<MowerSpawnerAuthoring>
        {
            public override void Bake(MowerSpawnerAuthoring authoring)
            {
                if (authoring.prefab == null)
                {
                    Debug.LogWarning($"MowerSpawnerAuthoring on '{authoring.name}' has no prefab assigned; the mower will not spawn.", authoring);
                    return;
                }

                Vector3 size = authoring.colliderSize;
                Quaternion offset = Quaternion.Euler(authoring.visualRotationOffsetEuler);
                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new MowerSpawner
                {
                    Prefab = GetEntity(authoring.prefab, TransformUsageFlags.Dynamic),
                    SpawnPosition = authoring.spawnPosition,
                    SpawnYawDegrees = authoring.spawnYawDegrees,
                    MoveSpeed = Mathf.Max(0f, authoring.moveSpeed),
                    DashCooldown = Mathf.Max(0f, authoring.dashCooldown),
                    DashSpeed = Mathf.Max(0f, authoring.dashSpeed),
                    DashTime = Mathf.Max(0f, authoring.dashTime),
                    MaxHealth = Mathf.Max(1f, authoring.maxHealth),
                    DamageSlowMultiplier = Mathf.Clamp(authoring.damageSlowMultiplier, 0f, 1f),
                    DamageSlowDuration = Mathf.Max(0f, authoring.damageSlowDuration),
                    IdleClipID = Mathf.Max(0, authoring.idleClipId),
                    MoveClipID = Mathf.Max(0, authoring.moveClipId),
                    TransitionDuration = Mathf.Max(0f, authoring.transitionDuration),
                    ModelRotationOffset = offset,
                    ModelScale = Mathf.Max(0.001f, authoring.visualScale),
                    ColliderSize = math.max((float3)size, new float3(0.05f, 0.05f, 0.05f))
                });
            }
        }
    }
}
