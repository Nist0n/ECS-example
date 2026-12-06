using Unity.Entities;

namespace Systems
{
    // Enableable state tags: only one of Idle/Run/Death is enabled at a time.
    public struct IdleState  : IComponentData, IEnableableComponent {}
    public struct RunState   : IComponentData, IEnableableComponent {}
    public struct DeathState : IComponentData, IEnableableComponent {}

    // Request tag set by combat/click systems to start the death transition.
    public struct DeathRequest : IComponentData, IEnableableComponent {}
}
