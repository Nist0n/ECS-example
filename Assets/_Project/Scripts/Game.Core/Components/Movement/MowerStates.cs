using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>Logical states of the mower (mirrored in <see cref="MowerStateEvent"/>).</summary>
    public enum MowerState : byte
    {
        Idle = 0,
        Move = 1,
        Damaged = 2,
        Dead = 3
    }

    // Enableable state tags. Exactly one of the four is enabled on a mower entity.
    // The per-entity entry flag and damage timer live in MowerStateData so jobs can
    // toggle the tags via EnabledRefRW/lookups without aliasing component handles.

    /// <summary>Enableable state: mower is standing still (idle animation).</summary>
    public struct MowerIdle : IComponentData, IEnableableComponent { }

    /// <summary>Enableable state: player moves the mower (8-direction facing, move animation).</summary>
    public struct MowerMove : IComponentData, IEnableableComponent { }

    /// <summary>
    /// Enableable state: mower was damaged and moves at reduced speed for
    /// <see cref="MowerStateData.DamagedRemaining"/> seconds still playing the move clip.
    /// </summary>
    public struct MowerDamaged : IComponentData, IEnableableComponent { }

    /// <summary>Enableable state: mower is dead; movement stops and the run ends (stub).</summary>
    public struct MowerDead : IComponentData, IEnableableComponent { }

    /// <summary>
    /// Shared data for the mower state machine: <see cref="JustEntered"/> is set on every
    /// transition and consumed once by the active state system's entry point (animation
    /// request + <see cref="MowerStateEvent"/>); <see cref="DamagedRemaining"/> is the
    /// remaining time in the Damaged state.
    /// </summary>
    public struct MowerStateData : IComponentData
    {
        public byte JustEntered;
        public float DamagedRemaining;
    }

    /// <summary>
    /// Per-frame transition requests written by <see cref="Game.Core.Systems.MowerDamageSystem"/>
    /// and consumed by the currently enabled state system.
    /// </summary>
    public struct MowerStateRequests : IComponentData
    {
        public byte Damage;
        public byte Death;
    }

    /// <summary>Health of the mower. Damage is applied via <see cref="MowerDamageRequest"/>.</summary>
    public struct MowerHealth : IComponentData
    {
        public float Current;
        public float Max;
    }

    /// <summary>
    /// Buffer on the mower entity. Any system can append a damage request; MowerDamageSystem
    /// consumes the buffer each FixedStep, applies health loss and asks the state machine to
    /// enter Damaged (or Dead when health reaches zero).
    /// </summary>
    public struct MowerDamageRequest : IBufferElementData
    {
        public float Amount;
    }

    /// <summary>
    /// Entry event appended by a state system when it enters a state. Consumed by the managed
    /// <c>MowerStateFeedbackSystem</c> — the extension point for sounds, VFX and other
    /// main-thread reactions to state entry.
    /// </summary>
    public struct MowerStateEvent : IBufferElementData
    {
        public MowerState State;
    }
}
