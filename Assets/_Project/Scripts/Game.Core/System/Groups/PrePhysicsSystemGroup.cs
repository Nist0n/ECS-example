using Unity.Entities;
using Unity.Physics.Systems;

namespace Game.Core.Systems
{
    /// <summary>Pre-physics systems (player control, rock brain/move, flow field), before PhysicsSystemGroup. AGENTS.md §2.2 / §5.1.</summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(PhysicsSystemGroup))]
    public partial class PrePhysicsSystemGroup : ComponentSystemGroup
    {
    }
}
