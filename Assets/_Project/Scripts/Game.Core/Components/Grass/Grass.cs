using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Marker and per-instance tuning for a grass tuft. Grass has no physics body and is steered
    /// directly through <see cref="Unity.Transforms.LocalTransform"/> by <c>GrassFleeSystem</c>.
    /// </summary>
    public struct Grass : IComponentData
    {
        public float Speed;
    }
}
