using Unity.Entities;
using UnityEngine;
using Game.Core.Components;

namespace Game.Presentation.Camera
{
    /// <summary>
    /// Applies the ECS <see cref="CameraRigState"/> to the Main Camera (orthographic, angled
    /// downward). The camera is a Unity engine object - it cannot be driven from pure ECS.
    /// </summary>
    public class CameraRig : MonoBehaviour
    {
        /// <summary>Downward pitch of the angled orthographic view (90 = top-down).</summary>
        const float CameraPitchDegrees = FieldSettings.CameraPitchDegrees;

        UnityEngine.Camera m_Camera;
        World m_World;
        EntityQuery m_Query;

        void Start()
        {
            m_Camera = UnityEngine.Camera.main;
            m_World = World.DefaultGameObjectInjectionWorld;

            if (m_Camera != null)
            {
                m_Camera.orthographic = true;
                m_Camera.clearFlags = CameraClearFlags.SolidColor;
                m_Camera.backgroundColor = new Color(0.192f, 0.302f, 0.475f);
                m_Camera.transform.rotation = Quaternion.Euler(CameraPitchDegrees, 0f, 0f);
            }

            if (m_World != null)
            {
                m_Query = m_World.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<CameraRigState>());
            }
        }

        void LateUpdate()
        {
            if (m_Camera == null || m_World == null || !m_World.IsCreated || m_Query == null)
                return;

            if (m_Query.CalculateEntityCount() != 1)
                return;

            var rigState = m_Query.GetSingleton<CameraRigState>();
            m_Camera.transform.position = new Vector3(rigState.Position.x, rigState.Position.y, rigState.Position.z);
            m_Camera.orthographicSize = rigState.Zoom;
            m_Camera.transform.rotation = Quaternion.Euler(CameraPitchDegrees, 0f, 0f);
        }
    }
}
