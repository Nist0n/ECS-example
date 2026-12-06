using Unity.Entities;

namespace Game.Core.Systems
{
    /// <summary>Input gathering, inside VariableRate (after input read). AGENTS.md §2.2 / §5.1.</summary>
    [UpdateInGroup(typeof(VariableRateSimulationSystemGroup))]
    [UpdateAfter(typeof(BeginVariableRateSimulationEntityCommandBufferSystem))]
    public partial class InputSystemGroup : ComponentSystemGroup
    {
    }
}
