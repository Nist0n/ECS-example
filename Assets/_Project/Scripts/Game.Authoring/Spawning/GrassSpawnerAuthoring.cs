using Game.Core.Components;
using Unity.Entities;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Put this component on a GameObject in the Field subscene and assign the grass tuft prefab.
    /// The baker converts the prefab reference and tuning into the <see cref="GrassSpawner"/>
    /// singleton consumed by <c>GrassSpawnSystem</c> and <c>GrassFleeSystem</c>.
    /// </summary>
    public class GrassSpawnerAuthoring : MonoBehaviour
    {
        public GameObject prefab;

        [Min(0f)] public float spawnHeight = 0f;
        [Min(1)] public int maxAlive = FieldSettings.MaxGrassCount;
        [Min(1)] public int spawnPerStep = 500;
        [Min(0.1f)] public float fleeRadius = 4f;
        [Min(0f)] public float minSpeed = 10f;
        [Min(0f)] public float maxSpeed = 14f;
        [Min(0.01f)] public float minScale = 0.75f;
        [Min(0.01f)] public float maxScale = 1.3f;

        public class GrassSpawnerBaker : Baker<GrassSpawnerAuthoring>
        {
            public override void Bake(GrassSpawnerAuthoring authoring)
            {
                if (authoring.prefab == null)
                {
                    Debug.LogWarning($"GrassSpawnerAuthoring on '{authoring.name}' has no prefab assigned; grass will not spawn.", authoring);
                    return;
                }

                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new GrassSpawner
                {
                    Prefab = GetEntity(authoring.prefab, TransformUsageFlags.Dynamic),
                    SpawnHeight = authoring.spawnHeight,
                    MaxAlive = Mathf.Clamp(authoring.maxAlive, 1, FieldSettings.MaxGrassCount),
                    SpawnPerStep = Mathf.Max(1, authoring.spawnPerStep),
                    FleeRadius = Mathf.Max(0.1f, authoring.fleeRadius),
                    MinSpeed = Mathf.Min(authoring.minSpeed, authoring.maxSpeed),
                    MaxSpeed = Mathf.Max(authoring.minSpeed, authoring.maxSpeed),
                    MinScale = Mathf.Min(authoring.minScale, authoring.maxScale),
                    MaxScale = Mathf.Max(authoring.minScale, authoring.maxScale)
                });
            }
        }
    }
}
