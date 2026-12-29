using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Enabled while a grass tuft is idle (standing still, idle animation).
    /// All grass entities carry all three state components; exactly one is enabled at a time.
    /// </summary>
    public struct GrassIdle : IComponentData, IEnableableComponent { }

    /// <summary>
    /// Enabled while a grass tuft is fleeing from the mower (movement + flee animation).
    /// </summary>
    public struct GrassFlee : IComponentData, IEnableableComponent { }

    /// <summary>
    /// Enabled when a grass tuft is cut/dead. <c>GrassDeadSystem</c> records the kill and
    /// destroys the entity in the same frame, so dead tufts disappear immediately.
    /// </summary>
    public struct GrassDead : IComponentData, IEnableableComponent { }
}
