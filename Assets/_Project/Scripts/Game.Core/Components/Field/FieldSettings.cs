using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Shared field tuning for the current MVP slice. The visual ground mesh is a 10×10 Unity
    /// plane scaled by <see cref="GroundScale"/> (→ 80×80 world units), so <see cref="HalfExtent"/>
    /// must stay in sync with that scale. AGENTS.md §3.7 / §7.2.
    /// </summary>
    public static class FieldSettings
    {
        /// <summary>Field spans [-HalfExtent, +HalfExtent] on X and Z.</summary>
        public const float HalfExtent = 40f;

        /// <summary>Uniform scale applied to the 10×10 ground plane in the Field subscene.</summary>
        public const float GroundScale = 8f;

        /// <summary>
        /// Pathfinding grid cell size (metres). Half-metre cells keep narrow gaps usable: a corridor of
        /// width ≥ 0.5 m always contains a cell centre, so no physically passable gap gets sealed.
        /// </summary>
        public const float CellSize = 0.5f;

        /// <summary>Placeholder rock radius (sphere).</summary>
        public const float RockRadius = 0.5f;

        /// <summary>Orthographic half-height of the top-down camera (kept in sync with CameraSystem).</summary>
        public const float CameraZoom = 12f;

        /// <summary>Camera height above the field.</summary>
        public const float CameraHeight = 20f;
    }
}
