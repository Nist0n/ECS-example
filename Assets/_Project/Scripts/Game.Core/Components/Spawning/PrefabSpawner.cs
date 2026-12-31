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

        // Contact damage dealt to the mower.
        public float Damage;

        // Delay between a rock disappearing (hit or lifetime expiry) and its random respawn.
        public float MinRespawnDelay;
        public float MaxRespawnDelay;

        // A rock relocates after this long even if it never touched the mower.
        public float MinLifetime;
        public float MaxLifetime;
    }
}
