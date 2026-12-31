using Unity.Entities;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Init, OrderFirst. Creates the singleton runtime components (RunState, PlayerIntent,
    /// CameraRigState, GrassCutStats, GameFlowSettings) before any other system starts.
    /// The initial run seed comes from UnityEngine.Random so every play session gets a different
    /// field layout; later runs are re-seeded by GameFlowSystem the same way.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup), OrderFirst = true)]
    public partial struct CoreInitSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            var em = state.EntityManager;

            // GameFlowAuthoring is optional: use its values when baked, otherwise defaults.
            float autoRestartDelay = 1.5f;
            byte startInMenu = 0;
            var settingsQuery = em.CreateEntityQuery(ComponentType.ReadOnly<GameFlowSettings>());
            bool hasSettings = settingsQuery.CalculateEntityCount() > 0;
            if (hasSettings)
            {
                var baked = settingsQuery.GetSingleton<GameFlowSettings>();
                autoRestartDelay = baked.AutoRestartDelay;
                startInMenu = baked.StartInMenu;
            }
            settingsQuery.Dispose();

            // Singleton = an entity carrying exactly one component.
            // AddComponentData adds the component to a fresh entity.
            var runStateEntity = em.CreateEntity();
            em.AddComponentData(runStateEntity, new RunState
            {
                Phase = startInMenu != 0 ? RunPhase.Menu : RunPhase.Playing,
                Generation = 1,
                Rng = new Unity.Mathematics.Random((uint)UnityEngine.Random.Range(1, int.MaxValue))
            });

            if (!hasSettings)
            {
                // No authoring in the scene: create the default settings singleton.
                var settingsEntity = em.CreateEntity();
                em.AddComponentData(settingsEntity, new GameFlowSettings { AutoRestartDelay = autoRestartDelay });
            }

            var playerIntentEntity = em.CreateEntity();
            em.AddComponentData(playerIntentEntity, new PlayerIntent());

            var cameraStateEntity = em.CreateEntity();
            em.AddComponentData(cameraStateEntity, new CameraRigState());

            var grassStatsEntity = em.CreateEntity();
            em.AddComponentData(grassStatsEntity, new GrassCutStats());
        }

        public void OnUpdate(ref SystemState state)
        {
            // One-time init - no per-frame work.
        }
    }
}
