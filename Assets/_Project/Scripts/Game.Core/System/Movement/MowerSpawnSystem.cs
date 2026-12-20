using System.Collections.Generic;
using Unity.Entities;
using Unity.Entities.Graphics;
using Unity.Rendering;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;
using Game.Core.Components;

namespace Game.Core.Systems
{
    /// <summary>
    /// Holds the managed render resources (Mesh + Material) for the mower so they are not
    /// garbage-collected. The RenderMeshArray shared component stores UnityObjectRef handles
    /// to these objects; keeping them alive in managed memory keeps the references valid.
    /// (Placeholder: static mutable holder — to be replaced by proper authoring later.)
    /// </summary>
    public static class MowerRenderData
    {
        public static UnityEngine.Mesh MowerMesh;
        public static UnityEngine.Material MowerMaterial;

        /// <summary>Creates a unit cube mesh programmatically (avoids GetBuiltinResource,
        /// which crashes when called during bootstrap's OnCreate).</summary>
        public static UnityEngine.Mesh GetOrCreateCube()
        {
            if (MowerMesh != null)
                return MowerMesh;

            var vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f), // 0
                new Vector3( 0.5f, -0.5f, -0.5f), // 1
                new Vector3( 0.5f,  0.5f, -0.5f), // 2
                new Vector3(-0.5f,  0.5f, -0.5f), // 3
                new Vector3(-0.5f, -0.5f,  0.5f), // 4
                new Vector3( 0.5f, -0.5f,  0.5f), // 5
                new Vector3( 0.5f,  0.5f,  0.5f), // 6
                new Vector3(-0.5f,  0.5f,  0.5f), // 7
            };
            var indices = new[]
            {
                // Back face (-z)
                0, 2, 1, 0, 3, 2,
                // Front face (+z)
                4, 5, 6, 4, 6, 7,
                // Left face (-x)
                0, 4, 7, 0, 7, 3,
                // Right face (+x)
                1, 2, 6, 1, 6, 5,
                // Bottom face (-y)
                0, 1, 5, 0, 5, 4,
                // Top face (+y) — clockwise when viewed from above (top-down camera)
                3, 7, 6, 3, 6, 2,
            };

            var mesh = new UnityEngine.Mesh();
            mesh.vertices = vertices;
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds(); // required: RenderBounds is derived from mesh.bounds
            MowerMesh = mesh;
            return mesh;
        }
    }

    /// <summary>
    /// Spawns the placeholder cube mower as a dynamic physics body (gravity 0, top-down)
    /// with render components (Entities Graphics). One-time, idempotent.
    /// The spawn runs in OnUpdate (first frame) rather than OnCreate, because managed Unity
    /// asset operations (Mesh/Material/Shader) are not safe during bootstrap's OnCreate.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial struct MowerSpawnSystem : ISystem
    {
        const float MowerMoveSpeed = 8f;
        const float MowerDashCooldown = 2f;
        const float MowerDashSpeed = 20f;
        const float MowerDashTime = 0.2f;

        bool m_Done;

        public void OnUpdate(ref SystemState state)
        {
            if (m_Done)
                return;

            // Idempotency: spawn only if no player exists yet.
            var playerQuery = SystemAPI.QueryBuilder().WithAll<PlayerTag>().Build();
            if (!playerQuery.IsEmptyIgnoreFilter)
            {
                m_Done = true;
                return;
            }

            var em = state.EntityManager;
            Entity mower = em.CreateEntity(typeof(LocalTransform));

            // Movement / state.
            // IMPORTANT: use FromPosition — the default LocalTransform has Scale = 0 and an
            // invalid (0,0,0,0) rotation, which makes the mesh invisible (zero matrix).
            var spawnTransform = LocalTransform.FromPosition(new float3(0f, 0.5f, 0f));
            em.SetComponentData(mower, spawnTransform);
            em.AddComponentData(mower, new LocalToWorld { Value = spawnTransform.ToMatrix() });
            em.AddComponentData(mower, new PlayerTag());
            em.AddComponentData(mower, new MowerStats
            {
                MoveSpeed = MowerMoveSpeed,
                DashCooldown = MowerDashCooldown,
                DashSpeed = MowerDashSpeed,
                DashTime = MowerDashTime
            });
            em.AddComponentData(mower, new DashState());

            // Physics — dynamic body, gravity 0 (top-down).
            // PhysicsWorldIndex is REQUIRED: BuildPhysicsWorld only simulates entities that carry it.
            em.AddSharedComponent(mower, new PhysicsWorldIndex(0));
            em.AddComponentData(mower, new PhysicsVelocity());
            var massProperties = MassProperties.CreateBox(new float3(1f, 1f, 1f));
            // Heavy mower: rocks collide with it physically, but cannot shove it across the field.
            em.AddComponentData(mower, PhysicsMass.CreateDynamic(massProperties, 1000f));
            em.AddComponentData(mower, new PhysicsGravityFactor { Value = 0f });

            var boxGeometry = new BoxGeometry { Orientation = quaternion.identity, Size = new float3(1f, 1f, 1f) };
            em.AddComponentData(mower, new PhysicsCollider { Value = Unity.Physics.BoxCollider.Create(boxGeometry) });

            // Render — programmatic cube mesh + material via RenderMeshArray
            var cubeMesh = MowerRenderData.GetOrCreateCube();
            // Always create a fresh material to avoid stale static state between play sessions.
            // URP Unlit: property is _BaseColor; falls back to the built-in unlit shader.
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            var material = new UnityEngine.Material(shader);
            material.SetColor("_BaseColor", new Color(0.2f, 0.8f, 0.2f));
            MowerRenderData.MowerMaterial = material;

            // Use the constructor API for runtime entity creation (per Entities Graphics docs)
            var renderMeshArray = new RenderMeshArray(
                new UnityEngine.Material[] { material },
                new UnityEngine.Mesh[] { cubeMesh });

            var materialMeshInfo = MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0);
            var renderMeshDescription = new RenderMeshDescription(
                shadowCastingMode: ShadowCastingMode.Off,
                receiveShadows: false);
            RenderMeshUtility.AddComponents(mower, em, renderMeshDescription, renderMeshArray, materialMeshInfo);

            m_Done = true;
        }
    }
}
