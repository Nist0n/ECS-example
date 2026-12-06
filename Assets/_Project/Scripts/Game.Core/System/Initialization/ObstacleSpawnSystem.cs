using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Rendering;
using Unity.Transforms;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Init, after the mower exists. Scatters static placeholder cubes ("obstacles") across the field.
    /// Each cube is a static Unity Physics body (collider + world index, no velocity) and carries a
    /// <see cref="GridObstacle"/> so <c>ObstacleGridBuildSystem</c> can block its cells.
    /// Runs once. AGENTS.md §4.1 / §9.1 п.9.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateAfter(typeof(MowerSpawnSystem))]
    public partial struct ObstacleSpawnSystem : ISystem
    {
        const int ObstacleCount = 28;
        const float MinPlayerClearance = 12f;
        const float EdgeMargin = 2f;

        bool m_Done;

        public void OnUpdate(ref SystemState state)
        {
            if (m_Done)
                return;
            m_Done = true;

            var em = state.EntityManager;
            var rng = new Random(0x0B57AC1Eu);

            var centers = new System.Collections.Generic.List<float3>();
            var radii = new System.Collections.Generic.List<float>();

            var mesh = PrimitiveRenderData.CubeMesh;
            var material = PrimitiveRenderData.ObstacleMaterial;
            var renderMeshArray = PrimitiveRenderData.CreateRenderMeshArray(mesh, material);
            var description = PrimitiveRenderData.CreateStaticDescription();

            float limit = FieldSettings.HalfExtent;

            for (int i = 0; i < ObstacleCount; i++)
            {
                float size = rng.NextFloat(1.4f, 2.8f);
                float half = size * 0.5f;

                bool placed = false;
                float3 position = default;

                for (int attempt = 0; attempt < 40 && !placed; attempt++)
                {
                    float x = rng.NextFloat(-limit + half + EdgeMargin, limit - half - EdgeMargin);
                    float z = rng.NextFloat(-limit + half + EdgeMargin, limit - half - EdgeMargin);
                    position = new float3(x, half, z);

                    // Keep the mower's spawn area clear.
                    if (math.length(position.xz) < MinPlayerClearance + half)
                        continue;

                    bool overlaps = false;
                    for (int k = 0; k < centers.Count; k++)
                    {
                        float minDistance = half + radii[k] + 2f;
                        if (math.distancesq(position.xz, centers[k].xz) < minDistance * minDistance)
                        {
                            overlaps = true;
                            break;
                        }
                    }
                    if (overlaps)
                        continue;

                    placed = true;
                }

                if (!placed)
                    continue;

                centers.Add(position);
                radii.Add(half);

                var entity = em.CreateEntity();

                // Rendering: unit cube mesh scaled by the transform. Physics: collider built at the
                // real size (Unity Physics ignores LocalTransform scale for collision geometry).
                var transform = LocalTransform.FromPositionRotationScale(position, quaternion.identity, size);
                em.AddComponentData(entity, transform);
                em.AddComponentData(entity, new LocalToWorld { Value = transform.ToMatrix() });
                em.AddComponentData(entity, new GridObstacle { Radius = half });
                em.AddSharedComponent(entity, new PhysicsWorldIndex(0));

                var geometry = new BoxGeometry
                {
                    Orientation = quaternion.identity,
                    Size = new float3(size, size, size)
                };
                em.AddComponentData(entity, new PhysicsCollider { Value = BoxCollider.Create(geometry) });

                RenderMeshUtility.AddComponents(entity, em, description, renderMeshArray,
                    MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0));
            }
        }
    }
}
