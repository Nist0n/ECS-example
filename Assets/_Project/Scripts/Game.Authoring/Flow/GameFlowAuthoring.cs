using Game.Core.Components;
using Unity.Entities;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Optional. Add it to any object in the Field subscene to tune game-flow settings without
    /// touching code. When this component is absent, CoreInitSystem uses the same defaults.
    /// </summary>
    public class GameFlowAuthoring : MonoBehaviour
    {
        [Tooltip("Seconds in GameOver before the next run starts automatically. Set 0 to wait for a UI Restart button.")]
        [Min(0f)] public float autoRestartDelay = 1.5f;

        [Tooltip("Start in the Menu phase (no world spawned) instead of immediately starting a run.")]
        public bool startInMenu = false;

        public class GameFlowAuthoringBaker : Baker<GameFlowAuthoring>
        {
            public override void Bake(GameFlowAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new GameFlowSettings
                {
                    AutoRestartDelay = Mathf.Max(0f, authoring.autoRestartDelay),
                    StartInMenu = (byte)(authoring.startInMenu ? 1 : 0)
                });
            }
        }
    }
}
