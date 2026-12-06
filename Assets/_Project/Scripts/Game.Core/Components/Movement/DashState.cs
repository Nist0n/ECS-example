using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>Per-entity dash state (cooldown / active / direction).</summary>
    public struct DashState : IComponentData
    {
        public float CooldownLeft;
        public float ActiveLeft;
        public float3 Direction;
    }
}
