using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton owned by the game-flow system. Baked from the optional
    /// <c>GameFlowAuthoring</c>; <c>CoreInitSystem</c> creates defaults when the authoring
    /// component is absent, so no scene setup is required.
    /// </summary>
    public struct GameFlowSettings : IComponentData
    {
        /// <summary>Seconds in GameOver before the next run starts automatically. 0 waits for UI.</summary>
        public float AutoRestartDelay;

        /// <summary>When non-zero, the game boots into the Menu phase instead of Playing.</summary>
        public byte StartInMenu;
    }
}
