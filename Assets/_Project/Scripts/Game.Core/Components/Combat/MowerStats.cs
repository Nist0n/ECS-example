using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Derived-state: base tuning ⊕ meta-upgrades ⊕ active-upgrades, rebuilt by StatsRecomputeSystem.
    /// MVP slice uses <see cref="MoveSpeed"/> and dash fields; remaining fields are reserved for future upgrades.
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
