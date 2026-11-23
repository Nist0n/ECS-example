using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Authoring
{
    public class EnemiesToSpawnAuthoring : MonoBehaviour
    {
        [SerializeField] public List<EnemyToSpawnType> enemiesToSpawn = new List<EnemyToSpawnType>();

        public class EnemiesToSpawnAuthoringBaker : Baker<EnemiesToSpawnAuthoring>
        {
            public override void Bake(EnemiesToSpawnAuthoring authoring)
            {
                BlobBuilder builder = new BlobBuilder(Allocator.Temp);

                ref var root = ref builder.ConstructRoot<CEnemies>();

                BlobBuilderArray<CEnemyType> blobBuilderArray = builder.Allocate(ref root.BlobEnemies, authoring.enemiesToSpawn.Count);

                for (int i = 0; i < authoring.enemiesToSpawn.Count; ++i)
                {
                    blobBuilderArray[i] = new CEnemyType()
                    {
                        EnemyType = authoring.enemiesToSpawn[i].EnemyType,
                    };
                }

                BlobAssetReference<CEnemies> blobAssetReference = builder.CreateBlobAssetReference<CEnemies>(Allocator.Persistent);
                builder.Dispose();
                AddBlobAsset(ref blobAssetReference, out _);

                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new EnemiesHolder
                {
                    EnemiesReference = blobAssetReference,
                });
            }
        }
    }

    public struct EnemiesHolder : IComponentData
    {
        public BlobAssetReference<CEnemies> EnemiesReference;
    }

    [Serializable]
    public class EnemyToSpawnType
    {
        public EnemyTypes EnemyType;
    }

    public struct CEnemies
    {
        public BlobArray<CEnemyType> BlobEnemies;
    }

    public struct CEnemyType
    {
        public EnemyTypes EnemyType;
    }

    public enum EnemyTypes : byte
    {
        Ranged,
        Melee,
        Green,
        Purple,
        Yellow,
    }
}