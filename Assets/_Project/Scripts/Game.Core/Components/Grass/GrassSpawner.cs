using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton configuration for spawning grass tufts around the camera.
    /// Added by <c>GrassSpawnerAuthoring</c> in the Field subscene.
    /// </summary>
    public struct GrassSpawner : IComponentData
    {
        public Entity Prefab;
        public float SpawnHeight;
        public int MaxAlive;
        public int SpawnPerStep;
        public float FleeRadius;
        public float MinSpeed;
        public float MaxSpeed;
        public float MinScale;
        public float MaxScale;
    }
}
