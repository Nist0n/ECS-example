using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton. Written by <see cref="Game.Core.Systems.CameraSystem"/> (ECS),
    /// read by the <see cref="Game.Presentation.Camera.CameraRig"/> MonoBehaviour. Presentation state only.
    /// </summary>
    public struct CameraRigState : IComponentData
    {
        public float3 Position;
        public float Zoom;
    }
}
