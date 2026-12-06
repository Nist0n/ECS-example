using Unity.Entities;

namespace Game.Core.Systems
{
    /// <summary>Flow systems (game flow, upgrade choice/apply, run end) — NOT paused. AGENTS.md §2.2 / §5.1.</summary>
    [UpdateInGroup(typeof(VariableRateSimulationSystemGroup))]
    public partial class FlowSystemGroup : ComponentSystemGroup
    {
    }
}
