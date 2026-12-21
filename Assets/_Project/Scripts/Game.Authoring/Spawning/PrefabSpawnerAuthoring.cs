using Game.Core.Components;
using Unity.Entities;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Put this component on a GameObject in the Field subscene and assign the animated prefab.
    /// The baker converts the prefab reference into a singleton used by <c>PrefabSpawnSystem</c>.
    /// </summary>
    public class PrefabSpawnerAuthoring : MonoBehaviour
    {
        public GameObject prefab;

        [Min(0.05f)] public float radius = 0.5f;
        public float spawnHeight = 0f;
        [Min(0f)] public float minSpeed = 2.6f;
        [Min(0f)] public float maxSpeed = 4.2f;
        [Min(1)] public int maxAlive = 30;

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
                    MaxAlive = Mathf.Max(1, authoring.maxAlive)
                });
            }
        }
    }
}
