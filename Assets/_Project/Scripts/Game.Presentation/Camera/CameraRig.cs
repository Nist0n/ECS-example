using Game.Core.Components;
using Unity.Entities;
using UnityEngine;

namespace Game.Presentation._Project.Scripts.Game.Presentation.Camera
{
    /// <summary>
    /// Applies the ECS <see cref="CameraRigState"/> to the Main Camera (perspective, looking at the
    /// mower from behind and above). The camera is a Unity engine object - it cannot be driven from
    /// pure ECS.
    /// </summary>
    public class CameraRig : MonoBehaviour
    {
        UnityEngine.Camera m_Camera;
        World m_World;
        EntityQuery m_Query;

        void Start()
        {
            m_Camera = UnityEngine.Camera.main;
            m_World = World.DefaultGameObjectInjectionWorld;

            if (m_Camera)
            {
                m_Camera.clearFlags = CameraClearFlags.SolidColor;
                m_Camera.backgroundColor = new Color(0.192f, 0.302f, 0.475f);
                m_Camera.orthographic = false;
                m_Camera.nearClipPlane = 0.3f;
                m_Camera.farClipPlane = 400f;
            }

            if (m_World != null)
            {
                m_Query = m_World.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<CameraRigState>());
            }
        }

        void LateUpdate()
        {
            if (!m_Camera || m_World == null || !m_World.IsCreated || m_Query == null) return;

            if (m_Query.CalculateEntityCount() != 1) return;

            var rigState = m_Query.GetSingleton<CameraRigState>();
            m_Camera.transform.position = rigState.Position;
            m_Camera.transform.rotation = rigState.Rotation;
            m_Camera.fieldOfView = rigState.FieldOfView;
        }
    }
}
