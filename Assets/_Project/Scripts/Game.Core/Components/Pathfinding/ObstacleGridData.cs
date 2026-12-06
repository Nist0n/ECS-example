using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton. Owns the static pathfinding grid built once after obstacles are scattered.
    /// The flow field is recomputed only when the player's cell changes, then sampled by every
    /// rock in <c>RockMoveSystem</c> — one shared BFS for all agents instead of per-agent A*.
    /// AGENTS.md §3.4 / §6.2.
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
        /// Direction toward the player, encoded as (dx,dy) in −1..1: code = (dy + 1) * 3 + (dx + 1).
        /// 255 = no direction (blocked / unreachable / player cell). Index = z * Size.x + x.
        /// </summary>
        public NativeArray<byte> Flow;

        /// <summary>BFS scratch distance (cells). Owned by <c>FlowFieldSystem</c>; reset every recompute.</summary>
        public NativeArray<ushort> Dist;

        /// <summary>BFS scratch FIFO queue. Owned by <c>FlowFieldSystem</c>.</summary>
        public NativeArray<int> Queue;

        /// <summary>Player cell the current flow was computed for.</summary>
        public int2 ComputedPlayerCell;

        /// <summary>0 = flow not computed yet for this grid.</summary>
        public byte HasFlow;
    }
}
