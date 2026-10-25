using MB;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Systems
{
    public struct CCursor : IComponentData
    {
        public float3 GroundPosition;
        public float3 RayOrigin;
        public float3 RayDirection;
        public bool LeftClickDown;
    }
    
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(UnitMoverSystem))]
    internal partial struct CursorPositionSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            EntityQuery cursorQuery = SystemAPI.QueryBuilder().WithAll<CCursor>().Build();
            if (cursorQuery.IsEmptyIgnoreFilter)
            {
                state.EntityManager.CreateEntity(typeof(CCursor));
            }
        }

        public void OnUpdate(ref SystemState state)
        {
            CCursor cursor = SystemAPI.GetSingleton<CCursor>();
            cursor.LeftClickDown = false;

            MousePosition mouse = MousePosition.Instance;
            if (mouse)
            {
                cursor.GroundPosition = mouse.GetPosition();

                Ray ray = mouse.GetRay();
                cursor.RayOrigin = ray.origin;
                cursor.RayDirection = ray.direction;

                cursor.LeftClickDown = mouse.LeftClickDown;
            }

            SystemAPI.SetSingleton(cursor);
        }
    }
}
