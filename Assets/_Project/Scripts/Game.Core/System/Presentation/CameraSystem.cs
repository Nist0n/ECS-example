using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Presentation. Reads the mower's LocalTransform, writes CameraRigState (position above + zoom).
    /// The camera itself is applied by the CameraRig MonoBehaviour.
    /// </summary>
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial struct CameraSystem : ISystem
    {
        const float CameraHeight = FieldSettings.CameraHeight;
        const float CameraZoom = FieldSettings.CameraZoom;
        const float CameraPitchDegrees = FieldSettings.CameraPitchDegrees;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<LocalTransform>();
            state.RequireForUpdate<CameraRigState>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var entity = SystemAPI.GetSingletonEntity<PlayerTag>();
            var transform = SystemAPI.GetComponent<LocalTransform>(entity);
            var cameraState = SystemAPI.GetSingletonRW<CameraRigState>();
            // Pull the camera back along -Z so the angled view axis passes through the mower.
            float backOffset = CameraHeight / math.tan(math.radians(CameraPitchDegrees));
            cameraState.ValueRW = new CameraRigState
            {
                Position = new float3(transform.Position.x, CameraHeight, transform.Position.z - backOffset),
                Zoom = CameraZoom
            };
        }
    }
}
