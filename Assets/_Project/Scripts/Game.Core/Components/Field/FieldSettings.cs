namespace Game.Core.Components
{
    /// <summary>
    /// Shared world, camera and streaming tuning. The world is infinite: gameplay only exists in
    /// a square window of chunks around the player's chunk (see <c>ChunkStreamSystem</c>).
    /// </summary>
    public static class FieldSettings
    {
        /// <summary>Pathfinding grid cell size in metres. Also the granularity of obstacle cells.</summary>
        public const float CellSize = 0.5f;

        /// <summary>Placeholder rock radius (sphere). Obstacles inflate the grid by this clearance.</summary>
        public const float RockRadius = 0.5f;

        /// <summary>Vertical field of view of the perspective camera in degrees.</summary>
        public const float CameraFieldOfView = 48f;

        /// <summary>Distance from the camera to its look-at target on the mower.</summary>
        public const float CameraDistance = 20f;

        /// <summary>Look-at target height above the mower root (slightly above the ground).</summary>
        public const float CameraTargetHeight = 0.6f;

        /// <summary>Downward pitch of the camera in degrees (90 = top-down).</summary>
        public const float CameraPitchDegrees = 55f;

        /// <summary>Hard upper bound for live grass tufts across all loaded chunks.</summary>
        public const int MaxGrassCount = 100000;

        // --- Infinite chunk streaming -----------------------------------------------------------------

        /// <summary>Edge length of one world chunk in metres.</summary>
        public const float ChunkSize = 20f;

        /// <summary>Chunks loaded around the player's chunk in every direction (Chebyshev radius).</summary>
        public const int ChunkLoadRadius = 2;

        /// <summary>Loaded window is (2 * radius + 1) chunks wide: 5 x 5 chunks = 100 x 100 m.</summary>
        public const int WindowChunksPerAxis = ChunkLoadRadius * 2 + 1;

        /// <summary>Grid cells per chunk along one axis (ChunkSize / CellSize = 40).</summary>
        public const int CellsPerChunkAxis = 40;

        /// <summary>Grid cells per window axis (WindowChunksPerAxis * CellsPerChunkAxis = 200).</summary>
        public const int WindowCellsPerAxis = WindowChunksPerAxis * CellsPerChunkAxis;

        /// <summary>Total pathfinding cells in the window (200 x 200 = 40000).</summary>
        public const int WindowCellCount = WindowCellsPerAxis * WindowCellsPerAxis;
    }
}
