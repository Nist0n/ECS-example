using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton. Owns the static pathfinding grid built once after obstacles are spawned.
    /// The flow field is recomputed only when the player's cell changes, then sampled by every
    /// rock in <c>RockMoveSystem</c> — one shared BFS for all agents instead of per-agent A*.
    /// </summary>
    public struct ObstacleGridData : IComponentData
    {
        /// <summary>Grid size in cells (X, Z).</summary>
        public int2 Size;

        /// <summary>Cell size in metres.</summary>
        public float CellSize;

        /// <summary>World-space XZ coordinate of cell (0,0).</summary>
        public float2 Origin;

        /// <summary>1 = blocked (obstacle / field border), 0 = walkable. Index = z * Size.x + x.</summary>
        public NativeArray<byte> Blocked;

        /// <summary>
        /// Direction toward the player: 0 = +X, 1 = -X, 2 = +Z, 3 = -Z,
        /// 4 = +X+Z, 5 = +X-Z, 6 = -X+Z, 7 = -X-Z, 255 = none.
        /// Index = z * Size.x + x.
        /// </summary>
        public NativeArray<byte> Flow;

        /// <summary>Player cell the current flow was computed for.</summary>
        public int2 PlayerCell;

        /// <summary>0 = flow not computed yet for this grid.</summary>
        public byte FlowValid;
    }
}
