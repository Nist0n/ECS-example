using Game.Core.Components;
using Unity.Entities;

namespace Game.Core.Systems
{
    /// <summary>
    /// Managed main-thread entry point for mower state changes. State systems append
    /// <see cref="MowerStateEvent"/> when they enter a state (JustEntered); this system
    /// consumes the events and runs the per-state entry actions: sounds, VFX, run-end hook.
    /// Add new per-state reactions inside <see cref="OnMowerStateEntered"/>.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(MowerDeadSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct MowerStateFeedbackSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            // State systems run as jobs and append to the event buffer; wait for them.
            state.Dependency.Complete();

            if (!SystemAPI.TryGetSingletonEntity<PlayerTag>(out Entity mower))
                return;

            var em = state.EntityManager;
            if (!em.HasComponent<MowerStateEvent>(mower))
                return;

            var events = em.GetBuffer<MowerStateEvent>(mower);
            if (events.Length == 0)
                return;

            bool enteredDead = false;
            for (int i = 0; i < events.Length; i++)
            {
                MowerState entered = events[i].State;
                if (entered == MowerState.Dead)
                    enteredDead = true;
                OnMowerStateEntered(entered);
            }
            events.Clear();

            if (enteredDead && SystemAPI.TryGetSingletonRW<RunState>(out var runState))
            {
                // Stub game end: stop the run. Future systems can react to RunPhase.RunEnded
                // (game over screen, stats, etc.).
                runState.ValueRW.Phase = RunPhase.RunEnded;
            }
        }

        /// <summary>
        /// Entry point for every mower state. Called once when the state is entered
        /// (Damaged is re-entered on every new hit). Put sound / VFX / gameplay hooks here.
        /// </summary>
        void OnMowerStateEntered(MowerState mowerState)
        {
            switch (mowerState)
            {
                case MowerState.Idle:
                    // ENTER IDLE: e.g. stop engine sound / idle engine loop.
                    break;

                case MowerState.Move:
                    // ENTER MOVE: e.g. start driving sound.
                    break;

                case MowerState.Damaged:
                    // ENTER DAMAGED: e.g. play hit sound / damage flash effect.
                    break;

                case MowerState.Dead:
                    // ENTER DEAD: e.g. explosion sound / death VFX.
                    break;
            }
        }
    }
}
