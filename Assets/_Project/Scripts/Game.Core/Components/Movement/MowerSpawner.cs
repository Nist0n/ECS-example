using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton baked from <c>MowerSpawnerAuthoring</c> in the Field subscene. Holds the
    /// user-assigned mower prefab and all spawn/state tuning for the mower.
    /// </summary>
    public struct MowerSpawner : IComponentData
    {
        public Entity Prefab;

        public float3 SpawnPosition;
        public float SpawnYawDegrees;

        // MowerStats values copied onto the spawned mower.
        public float MoveSpeed;
        public float DashCooldown;
        public float DashSpeed;
        public float DashTime;

        // Health / Damaged state.
        public float MaxHealth;
        public float DamageSlowMultiplier;
        public float DamageSlowDuration;

        // Animation.
        public int IdleClipID;
        public int MoveClipID;
        public float TransitionDuration;

        /// <summary>
        /// Visual correction applied to the root transform if the prefab's front/up are not
        /// +Z/+Y. Final root rotation = lookRotation * ModelRotationOffset. Also rotates the
        /// prefab's children (mesh, blade zone collider) consistently.
        /// </summary>
        public quaternion ModelRotationOffset;

        /// <summary>Uniform scale applied to the spawned mower root (visual + blade zone).</summary>
        public float ModelScale;

        /// <summary>Box collider size used for the mower's dynamic physics body.</summary>
        public float3 ColliderSize;
    }
}
