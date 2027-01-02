using Game.Core.Components;
using Unity.Collections;
using Unity.Entities;
using Unity.Scenes;

namespace Game.Core.Systems
{
    /// <summary>
    /// Init, OrderFirst. Creates the runtime singleton components (RunState, PlayerIntent,
    /// CameraRigState, CameraViewState, GrassCutStats, GameFlowSettings) before any other system
    /// starts. The initial run seed comes from UnityEngine.Random so every play session gets a
    /// different field layout; later runs are re-seeded by GameFlowSystem the same way.
    /// GameFlowSettings and RunState wait until the Field subscene finished streaming: the baked
    /// GameFlowAuthoring (when present) is not in the world on the first frame, and creating a
    /// default before it arrives would duplicate the singleton or ignore its StartInMenu value.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup), OrderFirst = true)]
    public partial struct CoreInitSystem : ISystem
    {
        bool m_RunInitialized;
        EntityQuery m_SettingsQuery;
        EntityQuery m_SceneQuery;

        public void OnCreate(ref SystemState state)
        {
            m_SettingsQuery = state.GetEntityQuery(ComponentType.ReadOnly<GameFlowSettings>());
            m_SceneQuery = state.GetEntityQuery(ComponentType.ReadOnly<SceneReference>());

            var em = state.EntityManager;

            var playerIntentEntity = em.CreateEntity();
            em.AddComponentData(playerIntentEntity, new PlayerIntent());

            var cameraStateEntity = em.CreateEntity();
            em.AddComponentData(cameraStateEntity, new CameraRigState());

            var cameraViewEntity = em.CreateEntity();
            em.AddComponentData(cameraViewEntity, new CameraViewState());

            var grassStatsEntity = em.CreateEntity();
            em.AddComponentData(grassStatsEntity, new GrassCutStats());
        }

        public void OnUpdate(ref SystemState state)
        {
            if (m_RunInitialized)
                return;

            var em = state.EntityManager;

            EntityQuery settingsQuery = m_SettingsQuery;
            int settingsCount = settingsQuery.CalculateEntityCount();

            // GameFlowAuthoring is optional: use its values when baked, otherwise defaults.
            // While the SubScene is still streaming in, don't decide yet.
            if (settingsCount == 0 && SubSceneStreaming.IsStreamingPending(state.WorldUnmanaged, m_SceneQuery))
                return;

            float autoRestartDelay = 1.5f;
            byte startInMenu = 0;
            if (settingsCount > 0)
            {
                using var bakedSettings = settingsQuery.ToComponentDataArray<GameFlowSettings>(Allocator.Temp);
                autoRestartDelay = bakedSettings[0].AutoRestartDelay;
                startInMenu = bakedSettings[0].StartInMenu;
            }

            // Singleton = an entity carrying exactly one component.
            // AddComponentData adds the component to a fresh entity.
            uint initialSeed = (uint)UnityEngine.Random.Range(1, int.MaxValue);
            var runStateEntity = em.CreateEntity();
            em.AddComponentData(runStateEntity, new RunState
            {
                Phase = startInMenu != 0 ? RunPhase.Menu : RunPhase.Playing,
                Generation = 1,
                Rng = new Unity.Mathematics.Random(initialSeed),
                Seed = initialSeed
            });

            if (settingsCount == 0)
            {
                // No authoring in the scene: create the default settings singleton.
                var settingsEntity = em.CreateEntity();
                em.AddComponentData(settingsEntity, new GameFlowSettings { AutoRestartDelay = autoRestartDelay });
            }

            m_RunInitialized = true;
        }
    }
}
