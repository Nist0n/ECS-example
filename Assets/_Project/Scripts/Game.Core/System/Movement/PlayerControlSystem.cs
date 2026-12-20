using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep, before physics. Reads PlayerIntent + MowerStats, writes PhysicsVelocity.
    /// Intent → velocity; camera-facing rotation.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(PhysicsSystemGroup))]
    public partial struct PlayerControlSystem : ISystem
    {
        EntityQuery m_Query;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<MowerStats>();
            state.RequireForUpdate<PhysicsVelocity>();

            // The custom query must contain every component the job reads/writes:
            // LocalTransform (ref), MowerStats (in), PhysicsVelocity (ref).
            m_Query = SystemAPI.QueryBuilder()
                .WithAll<PlayerTag, MowerStats, PhysicsVelocity, LocalTransform>()
                .Build();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var intent = SystemAPI.GetSingleton<PlayerIntent>();

            state.Dependency = new PlayerControlJob
            {
                Intent = intent
            }.Schedule(m_Query, state.Dependency);
        }

        [BurstCompile]
        public partial struct PlayerControlJob : IJobEntity
        {
            public PlayerIntent Intent;

            public void Execute(
                ref LocalTransform transform,
                in MowerStats stats,
                ref PhysicsVelocity velocity)
            {
                if (Intent.Move.x != 0f || Intent.Move.y != 0f)
                {
                    float3 dir = new float3(Intent.Move.x, 0f, Intent.Move.y);
                    transform.Rotation = quaternion.LookRotationSafe(dir, math.up());
                    velocity.Linear = dir * stats.MoveSpeed;
                }
                else
                {
                    velocity.Linear = float3.zero;
                }
                velocity.Angular = float3.zero;
            }
        }
    }
}
