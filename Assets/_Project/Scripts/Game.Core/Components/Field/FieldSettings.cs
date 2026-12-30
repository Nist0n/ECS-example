namespace Game.Core.Components
{
    /// <summary>
    /// Shared field and camera tuning for the current MVP slice. The visual ground mesh is a 10×10
    /// Unity plane scaled by <see cref="GroundScale"/> (→ 80×80 world units), so <see cref="HalfExtent"/>
    /// stays in sync with that scale.
    /// </summary>
    public static class FieldSettings
    {
        /// <summary>Field spans [-HalfExtent, +HalfExtent] on X and Z.</summary>
        public const float HalfExtent = 40f;

        /// <summary>Uniform scale applied to the 10×10 ground plane in the Field subscene.</summary>
        public const float GroundScale = 8f;

        /// <summary>Pathfinding grid cell size in metres.</summary>
        public const float CellSize = 0.5f;

        /// <summary>Placeholder rock radius (sphere).</summary>
        public const float RockRadius = 0.5f;

        /// <summary>Orthographic half-height of the angled camera.</summary>
        public const float CameraZoom = 12f;

        /// <summary>Camera height above the field.</summary>
        public const float CameraHeight = 20f;

        /// <summary>
        /// Downward pitch of the orthographic camera in degrees (90 = top-down, less = angled).
        /// The camera is offset backwards along -Z so its view axis passes through the mower.
        /// </summary>
        public const float CameraPitchDegrees = 55f;

        /// <summary>Hard upper bound for live grass tufts on the field.</summary>
        public const int MaxGrassCount = 100000;
    }
}
