using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Presentation. Reads the mower's LocalTransform and writes the perspective camera state:
    /// <see cref="CameraRigState"/> (camera position/rotation/FOV for the CameraRig MonoBehaviour)
    /// and <see cref="CameraViewState"/> (the ground quad the camera currently sees, used for
    /// grass culling, rock spawning and chunk streaming). The camera looks strictly at the mower.
    /// </summary>
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial struct CameraSystem : ISystem
    {
        const float CameraDistance = FieldSettings.CameraDistance;
        const float CameraPitchDegrees = FieldSettings.CameraPitchDegrees;
        const float FieldOfView = FieldSettings.CameraFieldOfView;
        const float TargetHeight = FieldSettings.CameraTargetHeight;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<LocalTransform>();
            state.RequireForUpdate<CameraRigState>();
            state.RequireForUpdate<CameraViewState>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var entity = SystemAPI.GetSingletonEntity<PlayerTag>();
            var transform = SystemAPI.GetComponent<LocalTransform>(entity);

            // Fixed downward pitch (no yaw): the camera sits behind and above the mower on -Z.
            quaternion rotation = quaternion.RotateX(math.radians(CameraPitchDegrees));
            float3 forward = math.mul(rotation, new float3(0f, 0f, 1f));
            float3 target = transform.Position + new float3(0f, TargetHeight, 0f);
            float3 position = target - forward * CameraDistance;

            var cameraState = SystemAPI.GetSingletonRW<CameraRigState>();
            cameraState.ValueRW = new CameraRigState
            {
                Position = position,
                Rotation = rotation,
                FieldOfView = FieldOfView
            };

            float aspect = UnityEngine.Screen.height > 0
                ? (float)UnityEngine.Screen.width / UnityEngine.Screen.height
                : 16f / 9f;

            var view = SystemAPI.GetSingletonRW<CameraViewState>();
            view.ValueRW = CameraViewMath.Build(position, rotation, FieldOfView, aspect, 0f);
        }
    }
}
