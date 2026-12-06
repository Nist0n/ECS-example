using Unity.Entities;

namespace Game.Core.Systems
{
    /// <summary>Gameplay systems (grass, rocks, waves, debris, stats), inside VariableRate. AGENTS.md §2.2 / §5.1.</summary>
    [UpdateInGroup(typeof(VariableRateSimulationSystemGroup))]
    public partial class GameplaySystemGroup : ComponentSystemGroup
    {
    }
}
