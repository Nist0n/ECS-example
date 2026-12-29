using Game.Core.Components;
using Unity.Entities;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Put this component on a GameObject in the Field subscene and assign the grass tuft prefab.
    /// The baker converts the prefab reference and tuning into the <see cref="GrassSpawner"/>
    /// singleton consumed by the grass spawn/state/cut systems.
    /// </summary>
    public class GrassSpawnerAuthoring : MonoBehaviour
    {
        public GameObject prefab;

        [Min(0f)] public float spawnHeight = 0f;
        [Min(1)] public int maxAlive = FieldSettings.MaxGrassCount;
        [Min(1)] public int spawnPerStep = 500;
        [Min(0.1f)] public float fleeRadius = 4f;
        [Min(0f)] public float fleeExitMargin = 0.5f;
        [Min(0f)] public float minSpeed = 10f;
        [Min(0f)] public float maxSpeed = 14f;
        [Min(0.01f)] public float minScale = 0.75f;
        [Min(0.01f)] public float maxScale = 1.3f;

        [Tooltip("Clip index (AnimationClipsAuthoring list order) for the idle state.")]
        [Min(0)] public int idleClipId = 0;

        [Tooltip("Clip index (AnimationClipsAuthoring list order) for the flee state.")]
        [Min(0)] public int fleeClipId = 1;

        [Tooltip("Blend duration in seconds between idle and flee animation clips.")]
        [Min(0f)] public float transitionDuration = 0.2f;

        [Tooltip("Experience recorded per cut tuft in GrassCutStats.PendingExperience.")]
        [Min(0)] public int experiencePerTuft = 1;

        public class GrassSpawnerBaker : Baker<GrassSpawnerAuthoring>
        {
            public override void Bake(GrassSpawnerAuthoring authoring)
            {
                if (authoring.prefab == null)
                {
                    Debug.LogWarning($"GrassSpawnerAuthoring on '{authoring.name}' has no prefab assigned; grass will not spawn.", authoring);
                    return;
                }

                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new GrassSpawner
                {
                    Prefab = GetEntity(authoring.prefab, TransformUsageFlags.Dynamic),
                    SpawnHeight = authoring.spawnHeight,
                    MaxAlive = Mathf.Clamp(authoring.maxAlive, 1, FieldSettings.MaxGrassCount),
                    SpawnPerStep = Mathf.Max(1, authoring.spawnPerStep),
                    FleeRadius = Mathf.Max(0.1f, authoring.fleeRadius),
                    FleeExitMargin = Mathf.Max(0f, authoring.fleeExitMargin),
                    MinSpeed = Mathf.Min(authoring.minSpeed, authoring.maxSpeed),
                    MaxSpeed = Mathf.Max(authoring.minSpeed, authoring.maxSpeed),
                    MinScale = Mathf.Min(authoring.minScale, authoring.maxScale),
                    MaxScale = Mathf.Max(authoring.minScale, authoring.maxScale),
                    IdleClipID = Mathf.Max(0, authoring.idleClipId),
                    FleeClipID = Mathf.Max(0, authoring.fleeClipId),
                    TransitionDuration = Mathf.Max(0f, authoring.transitionDuration),
                    ExperiencePerTuft = Mathf.Max(0, authoring.experiencePerTuft)
                });
            }
        }
    }
}
