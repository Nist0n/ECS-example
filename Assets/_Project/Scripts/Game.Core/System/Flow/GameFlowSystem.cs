using System;
using System.Collections.Concurrent;
using Game.Core.Components;
using Unity.Collections;
using Unity.Entities;
using Unity.Physics;

namespace Game.Core.Systems
{
    public enum GameCommand : byte
    {
        StartRun,
        RestartRun,
        ReturnToMenu
    }

    /// <summary>
    /// Single owner of the run state machine: Menu -> Playing -> GameOver, plus run restarts.
    /// Runs in Initialization before the spawn systems, so a reset rebuilds the whole run in the
    /// same frame. UI buttons do not change ECS data directly: they call <see cref="StartRun"/>,
    /// <see cref="RestartRun"/> or <see cref="ReturnToMenu"/>, which enqueue commands processed
    /// here. When the mower dies the system freezes the run, waits
    /// <see cref="GameFlowSettings.AutoRestartDelay"/> and resets it. Run-owned entities carry
    /// <see cref="RunScoped"/>; destroying them and bumping <see cref="RunState.Generation"/>
    /// makes every stateful system rebuild its part of the run without reloading the scene.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateBefore(typeof(MowerSpawnSystem))]
    public partial class GameFlowSystem : SystemBase
    {
        readonly ConcurrentQueue<GameCommand> m_Commands = new ConcurrentQueue<GameCommand>();

        EntityQuery m_RunScopedQuery;
        EntityQuery m_PlayerQuery;
        EntityQuery m_RockVelocityQuery;

        float m_GameOverElapsed;

        /// <summary>Raised on the main thread whenever the run phase changes (for UI screens).</summary>
        public event Action<RunPhase> PhaseChanged;

        public void StartRun() => m_Commands.Enqueue(GameCommand.StartRun);

        public void RestartRun() => m_Commands.Enqueue(GameCommand.RestartRun);

        public void ReturnToMenu() => m_Commands.Enqueue(GameCommand.ReturnToMenu);

        protected override void OnCreate()
        {
            RequireForUpdate<RunState>();
            RequireForUpdate<GameFlowSettings>();

            m_RunScopedQuery = GetEntityQuery(ComponentType.ReadOnly<RunScoped>());
            m_PlayerQuery = GetEntityQuery(ComponentType.ReadOnly<PlayerTag>());
            m_RockVelocityQuery = GetEntityQuery(ComponentType.ReadOnly<Rock>(), ComponentType.ReadWrite<PhysicsVelocity>());
        }

        protected override void OnUpdate()
        {
            if (!SystemAPI.TryGetSingleton<GameFlowSettings>(out var settings))
                return;

            // UI commands have priority over automatic transitions. Several clicks in one frame
            // collapse into a single reset using the last requested destination.
            GameCommand? requested = null;
            while (m_Commands.TryDequeue(out GameCommand command))
                requested = command;

            if (requested.HasValue)
            {
                RunPhase target = requested.Value == GameCommand.ReturnToMenu
                    ? RunPhase.Menu
                    : RunPhase.Playing;
                ResetRun(target);
                return;
            }

            Entity runStateEntity = SystemAPI.GetSingletonEntity<RunState>();
            RunState runState = EntityManager.GetComponentData<RunState>(runStateEntity);

            if (runState.Phase == RunPhase.Playing && IsMowerDead())
            {
                runState.Phase = RunPhase.GameOver;
                EntityManager.SetComponentData(runStateEntity, runState);
                m_GameOverElapsed = 0f;
                StopRocks();
                PhaseChanged?.Invoke(RunPhase.GameOver);
                return;
            }

            if (runState.Phase == RunPhase.GameOver && settings.AutoRestartDelay > 0f)
            {
                m_GameOverElapsed += SystemAPI.Time.DeltaTime;
                if (m_GameOverElapsed >= settings.AutoRestartDelay)
                    ResetRun(RunPhase.Playing);
            }
        }

        bool IsMowerDead()
        {
            if (m_PlayerQuery.IsEmptyIgnoreFilter)
                return false;

            Entity mower = m_PlayerQuery.GetSingletonEntity();

            if (EntityManager.HasComponent<MowerDead>(mower) &&
                EntityManager.IsComponentEnabled<MowerDead>(mower))
                return true;

            return EntityManager.HasComponent<MowerHealth>(mower) &&
                   EntityManager.GetComponentData<MowerHealth>(mower).Current <= 0f;
        }

        void StopRocks()
        {
            EntityManager.CompleteAllTrackedJobs();

            using var rocks = m_RockVelocityQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < rocks.Length; i++)
            {
                if (EntityManager.HasComponent<PhysicsVelocity>(rocks[i]))
                    EntityManager.SetComponentData(rocks[i], default(PhysicsVelocity));
            }
        }

        void ResetRun(RunPhase targetPhase)
        {
            EntityManager.CompleteAllTrackedJobs();

            // Destroy every run-owned root. DestroyEntity cascades through LinkedEntityGroup,
            // so animated prefabs and their children disappear with their root.
            using (var roots = m_RunScopedQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < roots.Length; i++)
                {
                    if (EntityManager.Exists(roots[i]))
                        EntityManager.DestroyEntity(roots[i]);
                }
            }

            if (SystemAPI.TryGetSingletonRW<GrassCutStats>(out var grassStats))
                grassStats.ValueRW = default;

            if (SystemAPI.TryGetSingletonRW<PlayerIntent>(out var intent))
                intent.ValueRW = default;

            Entity runStateEntity = SystemAPI.GetSingletonEntity<RunState>();
            RunState runState = EntityManager.GetComponentData<RunState>(runStateEntity);

            // UnityEngine.Random gives every run a fresh seed, so obstacles, grass and rock
            // respawns differ from run to run. The ECS RNG stays deterministic within one run.
            uint seed = (uint)UnityEngine.Random.Range(1, int.MaxValue);

            EntityManager.SetComponentData(runStateEntity, new RunState
            {
                Phase = targetPhase,
                Generation = runState.Generation + 1,
                Rng = new Unity.Mathematics.Random(seed),
                Seed = seed
            });

            m_GameOverElapsed = 0f;
            PhaseChanged?.Invoke(targetPhase);
        }
    }
}
