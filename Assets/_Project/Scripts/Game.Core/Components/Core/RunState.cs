using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    public enum RunPhase : byte { Menu, Playing, ChoosingUpgrade, GameOver }

    /// <summary>
    /// Singleton. Phase machine + per-run deterministic RNG. <see cref="Generation"/> is
    /// incremented on every run reset; stateful systems compare it with their cached value to
    /// drop per-run flags/timers without needing a scene reload.
    /// </summary>
    public struct RunState : IComponentData
    {
        public RunPhase Phase;
        public int Generation;
        public float RunTime;
        public int WaveIndex;
        public int RocksAlive;
        public int LevelUpPending;
        public Random Rng;

        /// <summary>Seed of the current run. Chunk content derives its own RNG from this seed and the chunk coordinate.</summary>
        public uint Seed;
    }

    /// <summary>
    /// Tag for entities owned by the current run (mower, rocks, grass, obstacles). The game-flow
    /// reset destroys every tagged root, so subscene entities and persistent singletons survive.
    /// </summary>
    public struct RunScoped : IComponentData { }
}
