using Authoring;
using MB;
using Unity.Collections;
using Unity.Entities;
using Unity.Physics;
using UnityEngine;

namespace Systems
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial struct EnemyClickDestroySystem : ISystem
    {
        private const float RayLength = 1000f;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<EndSimulationEntityCommandBufferSystem.Singleton>();
            state.RequireForUpdate<PhysicsWorldSingleton>();
        }

        public void OnUpdate(ref SystemState state)
        {
            if (!MousePosition.Instance) return;
            if (!MousePosition.Instance.LeftClickDown) return;

            UnityEngine.Ray ray = MousePosition.Instance.GetRay();
            if (ray.direction == Vector3.zero) return;
            
            PhysicsWorldSingleton physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>();

            RaycastInput input = new RaycastInput
            {
                Start = ray.origin,
                End = ray.GetPoint(RayLength),
                Filter = CollisionFilter.Default,
            };

            if (!physicsWorld.CastRay(input, out Unity.Physics.RaycastHit hit)) return;
            
            if (!SystemAPI.HasComponent<CStamina>(hit.Entity)) return;

            EntityCommandBuffer ecb = new EntityCommandBuffer(Allocator.Temp);

            ecb.DestroyEntity(hit.Entity);
            
            ecb.Playback(state.EntityManager);
        }
    }
}