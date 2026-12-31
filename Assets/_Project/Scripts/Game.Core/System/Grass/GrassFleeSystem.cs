using Game.Core.Components;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Game.Core.Systems
{
    /// <summary>
    /// FixedStep. Runs only for grass with <see cref="GrassFlee"/> enabled. Moves each tuft
    /// directly away from the mower and avoids obstacles through the blocked pathfinding grid.
    /// Once the mower is far enough away (with hysteresis), switches back to idle and requests
    /// the idle animation clip.
    /// </summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(GrassIdleSystem))]
    [UpdateBefore(typeof(GrassDeadSystem))]
    [UpdateBefore(typeof(Unity.Physics.Systems.PhysicsSystemGroup))]
    public partial struct GrassFleeSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<RunState>();
            state.RequireForUpdate<Grass>();
            state.RequireForUpdate<GrassSpawner>();
            state.RequireForUpdate<PlayerTag>();
            state.RequireForUpdate<ObstacleGridData>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (SystemAPI.GetSingleton<RunState>().Phase != RunPhase.Playing)
                return;

            var grid = SystemAPI.GetSingleton<ObstacleGridData>();
            var spawner = SystemAPI.GetSingleton<GrassSpawner>();
            var playerPosition = SystemAPI.GetComponent<LocalTransform>(
                SystemAPI.GetSingletonEntity<PlayerTag>()).Position;

            float exitRadius = spawner.FleeRadius + math.max(0f, spawner.FleeExitMargin);

            var job = new GrassFleeJob
            {
                Blocked = grid.Blocked.AsReadOnly(),
                Size = grid.Size,
                Origin = grid.Origin,
                CellSize = grid.CellSize,
                PlayerPosition = playerPosition.xz,
                FleeRadiusSq = spawner.FleeRadius * spawner.FleeRadius,
                ExitRadiusSq = exitRadius * exitRadius,
                DeltaTime = SystemAPI.Time.DeltaTime,
                IdleClipID = spawner.IdleClipID,
                TransitionDuration = spawner.TransitionDuration,
                IdleLookup = SystemAPI.GetComponentLookup<GrassIdle>(false),
                AnimationStateLookup = SystemAPI.GetComponentLookup<AnimationState>(true),
                AnimationTransitionLookup = SystemAPI.GetComponentLookup<AnimationTransition>(false)
            };

            // State jobs write enableable bits inside chunks, so run single-threaded to avoid races.
            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        public partial struct GrassFleeJob : IJobEntity
        {
            public NativeArray<byte>.ReadOnly Blocked;
            public int2 Size;
            public float2 Origin;
            public float CellSize;
            public float2 PlayerPosition;
            public float FleeRadiusSq;
            public float ExitRadiusSq;
            public float DeltaTime;

            public int IdleClipID;
            public float TransitionDuration;
            public ComponentLookup<GrassIdle> IdleLookup;
            [ReadOnly] public ComponentLookup<AnimationState> AnimationStateLookup;
            public ComponentLookup<AnimationTransition> AnimationTransitionLookup;

            void Execute(Entity entity, EnabledRefRW<GrassFlee> flee, ref LocalTransform transform, in Grass grass)
            {
                float2 position = transform.Position.xz;
                float2 away = position - PlayerPosition;
                float distanceSq = math.lengthsq(away);

                if (distanceSq >= ExitRadiusSq)
                {
                    flee.ValueRW = false;
                    IdleLookup.SetComponentEnabled(entity, true);
                    RequestClip(entity, IdleClipID);
                    return;
                }

                if (distanceSq >= FleeRadiusSq)
                    return;

                // Exactly under the mower: pick a deterministic direction instead of dividing by 0.
                float2 direction = distanceSq > 1e-8f
                    ? away * math.rsqrt(distanceSq)
                    : new float2(1f, 0f);

                // Turn the tuft so it faces away from the mower while fleeing.
                transform.Rotation = quaternion.LookRotationSafe(
                    new float3(direction.x, 0f, direction.y), math.up());

                float step = grass.Speed * DeltaTime;
                if (step <= 0f)
                    return;

                float2 next = position + direction * step;
                if (IsFree(next))
                {
                    MoveTo(ref transform, next);
                    return;
                }

                // Slide along the obstacle face when the direct escape path is blocked.
                float2 dx = new float2(direction.x * step, 0f);
                float2 dz = new float2(0f, direction.y * step);
                bool xFree = math.abs(dx.x) > 1e-6f && IsFree(position + dx);
                bool zFree = math.abs(dz.y) > 1e-6f && IsFree(position + dz);

                if (xFree && zFree)
                {
                    MoveTo(ref transform, position + (math.abs(direction.x) >= math.abs(direction.y) ? dx : dz));
                    return;
                }

                if (xFree)
                {
                    MoveTo(ref transform, position + dx);
                    return;
                }

                if (zFree)
                {
                    MoveTo(ref transform, position + dz);
                    return;
                }

                // Corner case: try both tangent directions, breaking ties by position hash.
                float2 tangent = new float2(-direction.y, direction.x) * step;
                bool positiveFree = IsFree(position + tangent);
                bool negativeFree = IsFree(position - tangent);

                if (positiveFree && negativeFree)
                {
                    uint hash = (uint)(math.abs(position.x * 73856093f) + math.abs(position.y * 19349663f));
                    MoveTo(ref transform, position + ((hash & 1u) == 0u ? tangent : -tangent));
                }
                else if (positiveFree)
                {
                    MoveTo(ref transform, position + tangent);
                }
                else if (negativeFree)
                {
                    MoveTo(ref transform, position - tangent);
                }
            }

            void RequestClip(Entity entity, int clipId)
            {
                if (!AnimationStateLookup.TryGetComponent(entity, out var animationState))
                    return;

                if (!AnimationTransitionLookup.TryGetComponent(entity, out var transition))
                    return;

                var info = new TransitionInfo
                {
                    TargetClipID = clipId,
                    TargetTime = 0f,
                    Duration = TransitionDuration
                };
                AnimationUtilities.StartAnimationTransition(info, animationState, ref transition);
                AnimationTransitionLookup[entity] = transition;
            }

            void MoveTo(ref LocalTransform transform, float2 position)
            {
                float y = transform.Position.y;
                transform.Position = new float3(position.x, y, position.y);
            }

            bool IsFree(float2 position)
            {
                int2 cell = (int2)math.floor((position - Origin) / CellSize);
                if (cell.x < 0 || cell.y < 0 || cell.x >= Size.x || cell.y >= Size.y)
                    return false;

                return Blocked[cell.y * Size.x + cell.x] == 0;
            }
        }
    }
}
