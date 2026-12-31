using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Rendering;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Init, after the mower exists. Scatters static placeholder cube obstacles across the field.
    /// Each cube is a static Unity Physics body with a <see cref="GridObstacle"/> so the grid builder
    /// can block its cells. Runs once.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateAfter(typeof(MowerSpawnSystem))]
    public partial struct ObstacleSpawnSystem : ISystem
    {
        const int ObstacleCount = 28;
        const float MinPlayerClearance = 10f;
        const float MinGapBetweenObstacles = 2f;
        const float EdgeMargin = 2f;

        public void OnUpdate(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingleton<RunState>(out RunState runState) ||
                runState.Phase != RunPhase.Playing)
                return;

            var obstacles = SystemAPI.QueryBuilder().WithAll<GridObstacle>().Build();
            if (!obstacles.IsEmptyIgnoreFilter)
                return;

            var em = state.EntityManager;
            // Use the per-run RNG (re-seeded from UnityEngine.Random on every reset) so each
            // run gets a different obstacle layout; the layout stays deterministic within a run.
            var rng = runState.Rng;

            var centers = new List<float2>(ObstacleCount);
            var halfExtents = new List<float>(ObstacleCount);

            var mesh = PrimitiveRenderData.CubeMesh;
            var material = PrimitiveRenderData.ObstacleMaterial;
            var renderMeshArray = PrimitiveRenderData.CreateRenderMeshArray(mesh, material);
            var description = PrimitiveRenderData.CreateStaticDescription();

            float limit = FieldSettings.HalfExtent;

            for (int i = 0; i < ObstacleCount; i++)
            {
                float size = rng.NextFloat(1.5f, 2.6f);
                float half = size * 0.5f;

                bool placed = false;
                float2 position = default;

                for (int attempt = 0; attempt < 40 && !placed; attempt++)
                {
                    float x = rng.NextFloat(-limit + half + EdgeMargin, limit - half - EdgeMargin);
                    float z = rng.NextFloat(-limit + half + EdgeMargin, limit - half - EdgeMargin);
                    position = new float2(x, z);

                    if (math.length(position) < MinPlayerClearance + half)
                        continue;

                    bool overlaps = false;
                    for (int k = 0; k < centers.Count; k++)
                    {
                        float minDistance = half + halfExtents[k] + MinGapBetweenObstacles;
                        if (math.distancesq(position, centers[k]) < minDistance * minDistance)
                        {
                            overlaps = true;
                            break;
                        }
                    }

                    if (!overlaps)
                        placed = true;
                }

                if (!placed)
                    continue;

                centers.Add(position);
                halfExtents.Add(half);

                var entity = em.CreateEntity();
                var transform = LocalTransform.FromPositionRotationScale(
                    new float3(position.x, half, position.y), quaternion.identity, size);

                em.AddComponentData(entity, transform);
                em.AddComponentData(entity, new LocalToWorld { Value = transform.ToMatrix() });
                em.AddComponentData(entity, new RunScoped());
                em.AddComponentData(entity, new GridObstacle { HalfExtent = half });
                em.AddSharedComponent(entity, new PhysicsWorldIndex(0));

                // LocalTransform.Scale already enlarges the unit cube (same scale as the render
                // mesh), and Unity Physics applies that scale to the collider geometry too. Keep the
                // geometry at unit size so the physical box matches the visual cube and the grid.
                var geometry = new BoxGeometry
                {
                    Orientation = quaternion.identity,
                    Size = new float3(1f, 1f, 1f)
                };
                em.AddComponentData(entity, new PhysicsCollider { Value = BoxCollider.Create(geometry) });

                RenderMeshUtility.AddComponents(entity, em, description, renderMeshArray,
                    MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0));
            }

            runState.Rng = rng;
            SystemAPI.GetSingletonRW<RunState>().ValueRW = runState;
        }
    }
}
