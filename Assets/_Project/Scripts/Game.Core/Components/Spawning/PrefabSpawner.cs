using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton configuration for spawning the animated prefab along the flow field.
    /// Added by <c>PrefabSpawnerAuthoring</c> in the Field subscene.
    /// </summary>
    public struct PrefabSpawner : IComponentData
    {
        public Entity Prefab;
        public float Radius;
        public float SpawnHeight;
        public float MinSpeed;
        public float MaxSpeed;
        public int MaxAlive;
    }
}
