using Unity.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Core.Systems
{
    /// <summary>
    /// Managed render resources shared by runtime-spawned placeholder entities (obstacles, rocks).
    /// RenderMeshArray stores UnityObjectRef handles to these objects, so they must stay referenced
    /// from managed memory. Statics can become "fake null" when exiting Play Mode, so every getter
    /// re-creates its asset if Unity reports it destroyed.
    /// </summary>
    public static class PrimitiveRenderData
    {
        static Mesh s_CubeMesh;
        static Mesh s_SphereMesh;
        static Material s_ObstacleMaterial;
        static Material s_RockMaterial;

        public static Mesh CubeMesh
        {
            get
            {
                if (s_CubeMesh == null)
                    s_CubeMesh = BuildCube();
                return s_CubeMesh;
            }
        }

        /// <summary>Unit cube mesh generated programmatically (used by obstacles).</summary>
        static Mesh BuildCube()
        {
            var vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f),
                new Vector3( 0.5f, -0.5f, -0.5f),
                new Vector3( 0.5f,  0.5f, -0.5f),
                new Vector3(-0.5f,  0.5f, -0.5f),
                new Vector3(-0.5f, -0.5f,  0.5f),
                new Vector3( 0.5f, -0.5f,  0.5f),
                new Vector3( 0.5f,  0.5f,  0.5f),
                new Vector3(-0.5f,  0.5f,  0.5f),
            };
            var indices = new[]
            {
                0, 2, 1, 0, 3, 2,
                4, 5, 6, 4, 6, 7,
                0, 4, 7, 0, 7, 3,
                1, 2, 6, 1, 6, 5,
                0, 1, 5, 0, 5, 4,
                3, 7, 6, 3, 6, 2,
            };

            var mesh = new Mesh();
            mesh.vertices = vertices;
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh SphereMesh
        {
            get
            {
                if (s_SphereMesh == null)
                    s_SphereMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
                if (s_SphereMesh == null)
                    s_SphereMesh = BuildSphere();
                return s_SphereMesh;
            }
        }

        public static Material ObstacleMaterial
        {
            get
            {
                if (s_ObstacleMaterial == null)
                    s_ObstacleMaterial = CreateUnlit(new Color(0.45f, 0.30f, 0.18f));
                return s_ObstacleMaterial;
            }
        }

        public static Material RockMaterial
        {
            get
            {
                if (s_RockMaterial == null)
                    s_RockMaterial = CreateUnlit(new Color(0.78f, 0.16f, 0.14f));
                return s_RockMaterial;
            }
        }

        public static RenderMeshArray CreateRenderMeshArray(Mesh mesh, Material material)
            => new RenderMeshArray(new[] { material }, new[] { mesh });

        public static RenderMeshDescription CreateStaticDescription()
            => new RenderMeshDescription(ShadowCastingMode.Off, false);

        static Material CreateUnlit(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");

            var material = new Material(shader);
            material.SetColor("_BaseColor", color);
            return material;
        }

        /// <summary>
        /// Fallback UV sphere (radius 0.5) used when the built-in Sphere.fbx resource is unavailable.
        /// Winding is outward-facing (counter-clockwise triangles) so it renders with back-face culling.
        /// </summary>
        static Mesh BuildSphere(int segments = 24, int rings = 16, float radius = 0.5f)
        {
            var vertices = new Vector3[(segments + 1) * (rings + 1)];
            int index = 0;

            for (int i = 0; i <= rings; i++)
            {
                float theta = Mathf.PI * i / rings;
                float sinTheta = Mathf.Sin(theta);
                float cosTheta = Mathf.Cos(theta);

                for (int j = 0; j <= segments; j++)
                {
                    float phi = 2f * Mathf.PI * j / segments;
                    vertices[index++] = new Vector3(
                        radius * sinTheta * Mathf.Cos(phi),
                        radius * cosTheta,
                        radius * sinTheta * Mathf.Sin(phi));
                }
            }

            var triangles = new int[segments * rings * 6];
            int t = 0;
            for (int i = 0; i < rings; i++)
            {
                int row = i * (segments + 1);
                int nextRow = (i + 1) * (segments + 1);

                for (int j = 0; j < segments; j++)
                {
                    int a = row + j;
                    int a1 = row + j + 1;
                    int b = nextRow + j;
                    int b1 = nextRow + j + 1;

                    triangles[t++] = a;
                    triangles[t++] = a1;
                    triangles[t++] = b;

                    triangles[t++] = a1;
                    triangles[t++] = b1;
                    triangles[t++] = b;
                }
            }

            var mesh = new Mesh();
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
