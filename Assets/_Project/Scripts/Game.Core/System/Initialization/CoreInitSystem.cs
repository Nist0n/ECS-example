using Unity.Entities;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Init, OrderFirst. Creates the singleton runtime components (RunState, PlayerIntent, CameraRigState)
    /// before any other system starts.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup), OrderFirst = true)]
    public partial struct CoreInitSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            var em = state.EntityManager;

            // Singleton = an entity carrying exactly one component.
            // AddComponentData adds the component to a fresh entity.
            var runStateEntity = em.CreateEntity();
            em.AddComponentData(runStateEntity, new RunState
            {
                Phase = RunPhase.Playing,
                Rng = new Unity.Mathematics.Random(0x9E3779B9u)
            });

            var playerIntentEntity = em.CreateEntity();
            em.AddComponentData(playerIntentEntity, new PlayerIntent());

            var cameraStateEntity = em.CreateEntity();
            em.AddComponentData(cameraStateEntity, new CameraRigState());

            var grassStatsEntity = em.CreateEntity();
            em.AddComponentData(grassStatsEntity, new GrassCutStats());
        }

        public void OnUpdate(ref SystemState state)
        {
            // One-time init — no per-frame work.
        }
    }
}
