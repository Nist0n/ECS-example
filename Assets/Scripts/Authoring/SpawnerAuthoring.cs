using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

public class SpawnerAuthoring : MonoBehaviour
{
    public float3 spawnBound1 = new float3(20, 0 ,0);
    public float3 spawnBound2 = new float3(0, 0, 20);
    public float spawnCooldown = 2f;

    public class SpawnerAuthoringBaker : Baker<SpawnerAuthoring>
    {
        public override void Bake(SpawnerAuthoring authoring)
        {
            Entity entity = GetEntity(TransformUsageFlags.None);

            AddComponent(entity, new CSpawner{
                SpawnBound1 = authoring.spawnBound1,
                SpawnBound2 = authoring.spawnBound2,
                SpawnCooldown = authoring.spawnCooldown,
            });
        }
    }
}

public struct CSpawner : IComponentData
{
    public float SpawnCooldown;
    public float3 SpawnPosition;
    public float3 SpawnBound1;
    public float3 SpawnBound2;
}
