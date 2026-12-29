using Unity.Entities;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton configuration for spawning and animating grass tufts across the field.
    /// Added by <c>GrassSpawnerAuthoring</c> in the Field subscene.
    /// </summary>
    public struct GrassSpawner : IComponentData
    {
        public Entity Prefab;
        public float SpawnHeight;
        public int MaxAlive;
        public int SpawnPerStep;
        public float FleeRadius;
        public float FleeExitMargin;
        public float MinSpeed;
        public float MaxSpeed;
        public float MinScale;
        public float MaxScale;

        /// <summary>Clip index in AnimationClipsAuthoring used while the tuft is idle.</summary>
        public int IdleClipID;

        /// <summary>Clip index in AnimationClipsAuthoring used while the tuft flees.</summary>
        public int FleeClipID;

        /// <summary>Duration of the inertial animation blend between idle and flee clips.</summary>
        public float TransitionDuration;

        /// <summary>Experience recorded per cut tuft in GrassCutStats.PendingExperience.</summary>
        public int ExperiencePerTuft;
    }
}
