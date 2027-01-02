using Game.Core.Components;
using Unity.Entities;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Put this component on a GameObject in the Field subscene to configure the infinite chunked
    /// world. Assign the chunk ground prefab (one tile, ChunkSize x ChunkSize metres, pivot at the
    /// centre of the tile). Obstacle prefabs are optional: when the list is empty the streaming
    /// system falls back to procedural cubes so gameplay still works.
    /// </summary>
    public class ChunkStreamingAuthoring : MonoBehaviour
    {
        [Header("Ground")]
        [Tooltip("Prefab of one ground chunk tile (20 x 20 m, pivot at the tile centre).")]
        public GameObject groundPrefab;

        [Header("Obstacles")]
        [Tooltip("Optional obstacle prefabs placed per chunk. Empty = procedural cubes.")]
        public GameObject[] obstaclePrefabs;

        [Tooltip("Number of obstacles generated in every chunk.")]
        [Min(0)] public int obstaclesPerChunk = 2;

        [Tooltip("Pathfinding half-extent (metres) used for prefab obstacles: the prefab must fit in a square of this half-size around its pivot.")]
        [Min(0.05f)] public float obstacleHalfExtent = 0.75f;

        [Header("Grass")]
        [Tooltip("Target number of grass tufts per chunk. Filled gradually, capped by GrassSpawner.maxAlive.")]
        [Min(0)] public int grassPerChunk = 4000;

        public class ChunkStreamingAuthoringBaker : Baker<ChunkStreamingAuthoring>
        {
            public override void Bake(ChunkStreamingAuthoring authoring)
            {
                if (authoring.groundPrefab == null)
                {
                    Debug.LogWarning(
                        $"ChunkStreamingAuthoring on '{authoring.name}' has no ground prefab assigned; chunks will have no ground visuals.",
                        authoring);
                }

                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new ChunkStreamingSettings
                {
                    GroundPrefab = authoring.groundPrefab != null
                        ? GetEntity(authoring.groundPrefab, TransformUsageFlags.Dynamic)
                        : Entity.Null,
                    GrassPerChunk = Mathf.Max(0, authoring.grassPerChunk),
                    ObstaclesPerChunk = Mathf.Max(0, authoring.obstaclesPerChunk),
                    ObstacleHalfExtent = Mathf.Max(0.05f, authoring.obstacleHalfExtent)
                });

                var prefabs = AddBuffer<ChunkObstaclePrefab>(entity);
                if (authoring.obstaclePrefabs != null)
                {
                    for (int i = 0; i < authoring.obstaclePrefabs.Length; i++)
                    {
                        GameObject prefab = authoring.obstaclePrefabs[i];
                        if (prefab == null)
                            continue;
                        prefabs.Add(new ChunkObstaclePrefab
                        {
                            Prefab = GetEntity(prefab, TransformUsageFlags.Dynamic)
                        });
                    }
                }
            }
        }
    }
}
