using Authoring;
using Unity.Entities;
using UnityEngine;

public class EnemiesHolderAuthoring : MonoBehaviour
{
    public GameObject rangedPrefab;
    public GameObject meleePrefab;
    public GameObject greenPrefab;

    public class EnemiesHolderBaker : Baker<EnemiesHolderAuthoring>
    {
        public override void Bake(EnemiesHolderAuthoring authoring)
        {
            Entity entity = GetEntity(TransformUsageFlags.Dynamic);

            AddComponent(entity, new CEnemiesHolder
            {
                RangedPrefab = GetEntity(authoring.rangedPrefab, TransformUsageFlags.Dynamic),
                MeleePrefab = GetEntity(authoring.meleePrefab, TransformUsageFlags.Dynamic),
                GreenPrefab = GetEntity(authoring.greenPrefab, TransformUsageFlags.Dynamic),
            });
        }
    }
}

public struct CEnemiesHolder : IComponentData
{
    public Entity RangedPrefab;
    public Entity MeleePrefab;
    public Entity GreenPrefab;
}