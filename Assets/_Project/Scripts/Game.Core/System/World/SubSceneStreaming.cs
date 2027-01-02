using Unity.Collections;
using Unity.Entities;
using Unity.Scenes;

namespace Game.Core.Systems
{
    /// <summary>
    /// Helper for systems that run in <c>InitializationSystemGroup</c> alongside SubScene streaming.
    /// Unity loads SubScenes asynchronously: on the first frames the baked authoring singletons
    /// (MowerSpawner, ChunkStreamingSettings, PrefabSpawner, GrassSpawner, ...) are not in the
    /// world yet. Systems must not mistake "not loaded yet" for "authoring is absent" - otherwise
    /// they create runtime fallbacks that duplicate the baked singletons once the SubScene arrives.
    /// </summary>
    public static class SubSceneStreaming
    {
        /// <summary>
        /// True while at least one scene/subscene registered in this world is still loading.
        /// Returns false when there are no scenes or all of them finished loading/failed.
        /// Allocates a temporary query; prefer the overload that takes a cached query in per-frame code.
        /// </summary>
        public static bool IsStreamingPending(WorldUnmanaged world)
        {
            using var query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<SceneReference>());
            return IsStreamingPending(world, query);
        }

        /// <summary>
        /// Same as <see cref="IsStreamingPending(WorldUnmanaged)"/> using a caller-cached query on
        /// <see cref="SceneReference"/> so per-frame checks do not allocate.
        /// </summary>
        public static bool IsStreamingPending(WorldUnmanaged world, EntityQuery sceneReferenceQuery)
        {
            using var scenes = sceneReferenceQuery.ToEntityArray(Allocator.Temp);

            for (int i = 0; i < scenes.Length; i++)
            {
                var state = SceneSystem.GetSceneStreamingState(world, scenes[i]);
                if (state == SceneSystem.SceneStreamingState.Loading ||
                    state == SceneSystem.SceneStreamingState.LoadedSectionEntities)
                    return true;
            }

            return false;
        }
    }
}
