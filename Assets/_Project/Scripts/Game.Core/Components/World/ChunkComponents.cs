using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>
    /// World chunk coordinate an entity belongs to (ground tile, obstacle, grass tuft). Chunks are
    /// <see cref="FieldSettings.ChunkSize"/> metres square; chunk (0,0) spans [0, 20) x [0, 20).
    /// </summary>
    public struct ChunkCoord : IComponentData
    {
        public int2 Value;
    }

    /// <summary>
    /// Singleton baked from <c>ChunkStreamingAuthoring</c> in the Field subscene (or defaulted at
    /// runtime when the authoring is absent). Holds the user-assigned chunk ground prefab and
    /// per-chunk content tuning. No prefab is required: without them the system still streams
    /// gameplay (obstacles fall back to procedural cubes) and just logs warnings.
    /// </summary>
    public struct ChunkStreamingSettings : IComponentData
    {
        /// <summary>User prefab for one ground tile (ChunkSize x ChunkSize). Null = no ground visuals.</summary>
        public Entity GroundPrefab;

        /// <summary>Target number of grass tufts inside one loaded chunk (filled progressively).</summary>
        public int GrassPerChunk;

        /// <summary>Number of obstacles generated deterministically per chunk.</summary>
        public int ObstaclesPerChunk;

        /// <summary>
        /// Pathfinding half-extent (metres) used for prefab obstacles. Subtrees are assumed to fit
        /// in a square of this half-size around the prefab pivot. Also used for the cube fallback
        /// as an upper bound for placement margins.
        /// </summary>
        public float ObstacleHalfExtent;
    }

    /// <summary>
    /// Dynamic buffer on the <see cref="ChunkStreamingSettings"/> entity: optional user prefabs used
    /// as obstacles. When empty, the system falls back to procedural cubes.
    /// </summary>
    [InternalBufferCapacity(4)]
    public struct ChunkObstaclePrefab : IBufferElementData
    {
        public Entity Prefab;
    }

    /// <summary>Chunk coordinate helpers shared by streaming, rocks and the grid.</summary>
    public static class ChunkMath
    {
        /// <summary>Chunk containing a world XZ position (floor division, works for negative coordinates).</summary>
        public static int2 ChunkOf(float2 position) => (int2)math.floor(position / FieldSettings.ChunkSize);

        /// <summary>World XZ of the min corner of a chunk.</summary>
        public static float2 ChunkOrigin(int2 coord) => (float2)coord * FieldSettings.ChunkSize;

        /// <summary>Window min corner chunk for the player's current chunk.</summary>
        public static int2 WindowMinChunk(int2 playerChunk) =>
            playerChunk - new int2(FieldSettings.ChunkLoadRadius, FieldSettings.ChunkLoadRadius);

        /// <summary>True when the chunk is inside the 5x5 streaming window anchored at <paramref name="windowMinChunk"/>.</summary>
        public static bool IsInsideWindow(int2 coord, int2 windowMinChunk)
        {
            int2 rel = coord - windowMinChunk;
            return rel.x >= 0 && rel.y >= 0 &&
                   rel.x < FieldSettings.WindowChunksPerAxis && rel.y < FieldSettings.WindowChunksPerAxis;
        }

        /// <summary>True when the chunk lies within the load radius of the player's chunk.</summary>
        public static bool IsWithinLoadRadius(int2 coord, int2 playerChunk)
        {
            int2 delta = math.abs(coord - playerChunk);
            return delta.x <= FieldSettings.ChunkLoadRadius && delta.y <= FieldSettings.ChunkLoadRadius;
        }

        /// <summary>Deterministic RNG seed for a chunk content stream (e.g. obstacles or grass).</summary>
        public static uint SeedFor(uint runSeed, int2 coord, uint salt)
        {
            uint hash = math.hash(new uint4((uint)coord.x, (uint)coord.y, runSeed, salt));
            return hash == 0u ? 1u : hash;
        }
    }
}
