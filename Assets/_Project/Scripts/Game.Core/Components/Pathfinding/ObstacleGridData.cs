using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton. Owns the windowed pathfinding grid: a fixed 200x200 cell (100x100 m) window of
    /// chunks around the player's chunk, rebuilt as <c>ChunkStreamSystem</c> loads/unloads chunks.
    /// The flow field is recomputed when the player's cell, the window origin (<see cref="GridVersion"/>)
    /// or the blocked cells change, then sampled by every rock in <c>RockMoveSystem</c>.
    /// </summary>
    public struct ObstacleGridData : IComponentData
    {
        /// <summary>Grid size in cells (X, Z). Fixed: FieldSettings.WindowCellsPerAxis squared.</summary>
        public int2 Size;

        /// <summary>Cell size in metres.</summary>
        public float CellSize;

        /// <summary>World-space XZ coordinate of cell (0,0). Equals windowMinChunk * ChunkSize.</summary>
        public float2 Origin;

        /// <summary>1 = blocked (obstacle / inflated obstacle), 0 = walkable. Index = z * Size.x + x.</summary>
        public NativeArray<byte> Blocked;

        /// <summary>
        /// Direction toward the player: 0 = +X, 1 = -X, 2 = +Z, 3 = -Z,
        /// 4 = +X+Z, 5 = +X-Z, 6 = -X+Z, 7 = -X-Z, 255 = none.
        /// Index = z * Size.x + x.
        /// </summary>
        public NativeArray<byte> Flow;

        /// <summary>1 per loaded chunk inside the window, indexed by chunk offset from WindowMinChunk.</summary>
        public NativeArray<byte> ChunkLoaded;

        /// <summary>Chunk coordinate of the window's min corner. int.MinValue until the first window.</summary>
        public int2 WindowMinChunk;

        /// <summary>Bumped whenever blocked cells or the window origin change; invalidates the flow field.</summary>
        public int GridVersion;

        /// <summary>Player cell the current flow was computed for.</summary>
        public int2 PlayerCell;

        /// <summary>0 = flow not computed yet for this grid version.</summary>
        public byte FlowValid;

        /// <summary>True when the chunk is currently loaded and its cells belong to the window.</summary>
        public bool IsChunkLoaded(int2 chunkCoord)
        {
            if (!ChunkLoaded.IsCreated)
                return false;

            int2 rel = chunkCoord - WindowMinChunk;
            if (rel.x < 0 || rel.y < 0 ||
                rel.x >= FieldSettings.WindowChunksPerAxis || rel.y >= FieldSettings.WindowChunksPerAxis)
                return false;

            return ChunkLoaded[rel.y * FieldSettings.WindowChunksPerAxis + rel.x] != 0;
        }
    }
}
