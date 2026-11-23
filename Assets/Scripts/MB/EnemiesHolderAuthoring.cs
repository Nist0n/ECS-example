using Authoring;
using Unity.Entities;
using UnityEngine;

public class EnemiesHolderAuthoring : MonoBehaviour
{
    public GameObject rangedPrefab;
    public GameObject meleePrefab;
    public GameObject greenPrefab;
    public GameObject purplePrefab;
    public GameObject yellowPrefab;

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
                PurplePrefab = GetEntity(authoring.purplePrefab, TransformUsageFlags.Dynamic),
                YellowPrefab = GetEntity(authoring.yellowPrefab, TransformUsageFlags.Dynamic),
            });
        }
    }
}

public struct CEnemiesHolder : IComponentData
{
    public Entity RangedPrefab;
    public Entity MeleePrefab;
    public Entity GreenPrefab;
    public Entity PurplePrefab;
    public Entity YellowPrefab;
}