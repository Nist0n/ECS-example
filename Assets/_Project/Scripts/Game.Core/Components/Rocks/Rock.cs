using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>
    /// Rock enemy (sphere). Moves toward the player along the flow field until it touches the
    /// mower or its lifetime expires; then it is removed and queued for a random respawn.
    /// </summary>
    public struct Rock : IComponentData
    {
        public float Radius;
        public float Speed;
        public float3 SpawnPosition;

        /// <summary>Seconds left before the rock relocates even if it never reached the mower.</summary>
        public float LifetimeRemaining;

        /// <summary>Set by <c>RockContactSystem</c> when the rock touches the mower this step.</summary>
        public byte HitMower;
    }

    /// <summary>
    /// Static obstacle that blocks the pathfinding grid (placeholder cube). Created by
    /// <c>ObstacleSpawnSystem</c>; consumed by <c>ObstacleGridBuildSystem</c>.
    /// </summary>
    public struct GridObstacle : IComponentData
    {
        /// <summary>Obstacle half-extent on XZ, used to inflate blocked grid cells.</summary>
        public float HalfExtent;
    }
}
