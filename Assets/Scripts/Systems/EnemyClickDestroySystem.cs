using Authoring;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;

namespace Systems
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(CursorPositionSystem))]
    internal partial struct EnemyClickDestroySystem : ISystem
    {
        private const float RayLength = 1000f;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PhysicsWorldSingleton>();
            state.RequireForUpdate<CCursor>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            CCursor cursor = SystemAPI.GetSingleton<CCursor>();
            if (!cursor.LeftClickDown) return;
            if (math.lengthsq(cursor.RayDirection) < 1e-12f) return;

            EntityCommandBuffer ecb = new EntityCommandBuffer(Allocator.TempJob);

            var job = new ClickDestroyJob
            {
                Ecb = ecb.AsParallelWriter(),
                World = SystemAPI.GetSingleton<PhysicsWorldSingleton>().PhysicsWorld,
                StaminaLookup = SystemAPI.GetComponentLookup<CStamina>(true),
                RayStart = cursor.RayOrigin,
                RayEnd = cursor.RayOrigin + cursor.RayDirection * RayLength,
            };

            state.Dependency = job.Schedule(state.Dependency);
            
            state.Dependency.Complete();
            ecb.Playback(state.EntityManager);
            ecb.Dispose();
        }

        [BurstCompile]
        public struct ClickDestroyJob : IJob
        {
            public EntityCommandBuffer.ParallelWriter Ecb;
            [ReadOnly] public PhysicsWorld World;
            [ReadOnly] public ComponentLookup<CStamina> StaminaLookup;
            public float3 RayStart;
            public float3 RayEnd;

            public void Execute()
            {
                RaycastInput input = new RaycastInput
                {
                    Start = RayStart,
                    End = RayEnd,
                    Filter = CollisionFilter.Default,
                };

                if (!World.CastRay(input, out RaycastHit hit)) return;
                if (!StaminaLookup.HasComponent(hit.Entity)) return;

                Ecb.DestroyEntity(0, hit.Entity);
            }
        }
    }
}
