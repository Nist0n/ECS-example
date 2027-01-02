using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Managed: reads WASD/Arrow keys (Input System + legacy fallback) → <see cref="PlayerIntent"/> singleton.
    /// Runs in FixedStep before player control. Gated by RunState.Phase.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(MowerIdleSystem))]
    public partial struct InputGatherSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            // CoreInitSystem delays creating RunState until the SubScene finished streaming.
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<PlayerIntent>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var runState = SystemAPI.GetSingleton<RunState>();

            float moveX = 0f;
            float moveY = 0f;

            // Primary: Input System Keyboard
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.wKey.isPressed)       moveY = 1f;
                if (keyboard.sKey.isPressed)       moveY = -1f;
                if (keyboard.dKey.isPressed)       moveX = 1f;
                if (keyboard.aKey.isPressed)       moveX = -1f;
                if (keyboard.upArrowKey.isPressed)     moveY = 1f;
                if (keyboard.downArrowKey.isPressed)   moveY = -1f;
                if (keyboard.rightArrowKey.isPressed)  moveX = 1f;
                if (keyboard.leftArrowKey.isPressed)   moveX = -1f;
            }

            // Fallback: legacy Input Manager (works with editor keyboard focus)
            if (moveX == 0f && moveY == 0f)
            {
                moveX = Input.GetAxisRaw("Horizontal");
                moveY = Input.GetAxisRaw("Vertical");
            }

            float2 move = new float2(moveX, moveY);

            // Normalize to length <= 1 (diagonal = full speed)
            float len = math.length(move);
            if (len > 1f)
                move = move / len;

            var intent = SystemAPI.GetSingletonRW<PlayerIntent>();
            intent.ValueRW = new PlayerIntent
            {
                Move = move,
                DashPressed = 0
            };

            // Gate: only allow movement when Playing
            if (runState.Phase != RunPhase.Playing)
                intent.ValueRW.Move = float2.zero;
        }
    }
}
