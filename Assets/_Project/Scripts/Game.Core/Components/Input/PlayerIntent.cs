using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton. Written by <see cref="Game.Core.Systems.InputGatherSystem"/> (managed),
    /// read by the mower state systems (<see cref="Game.Core.Systems.MowerMoveSystem"/>, etc.). Pure input intent — no gameplay logic.
    /// </summary>
    public struct PlayerIntent : IComponentData
    {
        public float2 Move;        // WASD, normalized
        public byte DashPressed;  // edge-trigger
    }
}
