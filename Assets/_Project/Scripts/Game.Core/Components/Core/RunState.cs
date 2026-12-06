using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    public enum RunPhase : byte { Menu, Playing, ChoosingUpgrade, RunEnded }

    /// <summary>Singleton. Phase machine + per-run deterministic RNG.</summary>
    public struct RunState : IComponentData
    {
        public RunPhase Phase;
        public float RunTime;
        public int WaveIndex;
        public int RocksAlive;
        public int LevelUpPending;
        public Random Rng;
    }
}
