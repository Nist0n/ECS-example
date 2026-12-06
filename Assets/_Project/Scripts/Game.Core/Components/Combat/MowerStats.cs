using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Derived-state: base tuning ⊕ meta-upgrades ⊕ active-upgrades, rebuilt by StatsRecomputeSystem.
    /// MVP slice uses <see cref="MoveSpeed"/>; remaining fields are reserved for the target architecture (AGENTS.md §3.5).
    /// </summary>
    public struct MowerStats : IComponentData
    {
        public float MoveSpeed;
        public float BladeRadius;
        public float BladeDamage;
        public float ContactDamageTaken;
        public float CollectRadius;
        public float ScoreGainMult;
        public float XpGainMult;
        public float PanicRadius;
        public float FlowerSpawnChance;
        public float DashCooldown;
        public float DashSpeed;
        public float DashTime;
    }
}
