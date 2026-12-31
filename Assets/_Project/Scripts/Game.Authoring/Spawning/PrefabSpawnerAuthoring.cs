using Game.Core.Components;
using Unity.Entities;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Put this component on a GameObject in the Field subscene and assign the animated prefab.
    /// The baker converts the prefab reference into a singleton used by <c>RockLifecycleSystem</c>.
    /// </summary>
    public class PrefabSpawnerAuthoring : MonoBehaviour
    {
        public GameObject prefab;

        [Min(0.05f)] public float radius = 0.5f;
        public float spawnHeight = 0f;
        [Min(0f)] public float minSpeed = 2.6f;
        [Min(0f)] public float maxSpeed = 4.2f;
        [Min(1)] public int maxAlive = 30;

        [Header("Combat")]
        [Tooltip("Damage dealt to the mower when a rock touches it. The rock disappears after the hit.")]
        [Min(0f)] public float damage = 10f;

        [Header("Lifetime / respawn")]
        [Tooltip("A rock relocates to a random off-screen spot after this many seconds even if it never reached the mower.")]
        [Min(0.1f)] public float minLifetime = 18f;
        [Min(0.1f)] public float maxLifetime = 28f;

        [Tooltip("Delay between a rock disappearing (hit or lifetime expiry) and its random respawn.")]
        [Min(0f)] public float minRespawnDelay = 2f;
        [Min(0f)] public float maxRespawnDelay = 4f;

        public class PrefabSpawnerBaker : Baker<PrefabSpawnerAuthoring>
        {
            public override void Bake(PrefabSpawnerAuthoring authoring)
            {
                if (authoring.prefab == null)
                {
                    Debug.LogWarning($"PrefabSpawnerAuthoring on '{authoring.name}' has no prefab assigned; nothing will spawn.", authoring);
                    return;
                }

                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new PrefabSpawner
                {
                    Prefab = GetEntity(authoring.prefab, TransformUsageFlags.Dynamic),
                    Radius = authoring.radius,
                    SpawnHeight = authoring.spawnHeight,
                    MinSpeed = Mathf.Min(authoring.minSpeed, authoring.maxSpeed),
                    MaxSpeed = Mathf.Max(authoring.minSpeed, authoring.maxSpeed),
                    MaxAlive = Mathf.Max(1, authoring.maxAlive),
                    Damage = Mathf.Max(0f, authoring.damage),
                    MinRespawnDelay = Mathf.Min(Mathf.Max(0f, authoring.minRespawnDelay), Mathf.Max(0f, authoring.maxRespawnDelay)),
                    MaxRespawnDelay = Mathf.Max(Mathf.Max(0f, authoring.minRespawnDelay), Mathf.Max(0f, authoring.maxRespawnDelay)),
                    MinLifetime = Mathf.Min(Mathf.Max(0.1f, authoring.minLifetime), Mathf.Max(0.1f, authoring.maxLifetime)),
                    MaxLifetime = Mathf.Max(Mathf.Max(0.1f, authoring.minLifetime), Mathf.Max(0.1f, authoring.maxLifetime))
                });
            }
        }
    }
}
