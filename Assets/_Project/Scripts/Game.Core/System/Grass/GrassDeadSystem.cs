using Game.Core.Components;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, after all other grass systems. Runs only for grass with <see cref="GrassDead"/>
    /// enabled: records the kill in <see cref="GrassCutStats"/> and immediately removes the
    /// entities so dead tufts disappear in the same frame.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(GrassFleeSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct GrassDeadSystem : ISystem
    {
        EntityQuery m_DeadQuery;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<GrassCutStats>();
            state.RequireForUpdate<GrassSpawner>();

            m_DeadQuery = state.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<Grass>(),
                ComponentType.ReadOnly<GrassDead>());
        }

        public void OnUpdate(ref SystemState state)
        {
            // Finish the jobs that may have enabled GrassDead earlier in this step.
            state.Dependency.Complete();

            if (SystemAPI.GetSingleton<RunState>().Phase != RunPhase.Playing)
                return;

            int deadCount = m_DeadQuery.CalculateEntityCount();
            if (deadCount == 0)
                return;

            var stats = SystemAPI.GetSingletonRW<GrassCutStats>();
            var spawner = SystemAPI.GetSingleton<GrassSpawner>();
            stats.ValueRW.TotalCut += deadCount;
            stats.ValueRW.PendingExperience += deadCount * math.max(0, spawner.ExperiencePerTuft);

            // Destroy one by one: animated prefabs own a LinkedEntityGroup, and the batch
            // DestroyEntity(query) overload requires every linked entity to match the query.
            using (var entities = m_DeadQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                    state.EntityManager.DestroyEntity(entities[i]);
            }
        }
    }
}
