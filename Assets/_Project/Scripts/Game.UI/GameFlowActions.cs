using Game.Core.Systems;
using Unity.Entities;
using UnityEngine;

namespace Game.UI
{
    /// <summary>
    /// Thin inspector-friendly facade over GameFlowSystem. Put it on any UI object and bind
    /// Button.OnClick to StartRun / RestartRun / ReturnToMenu; no per-button scripts are needed.
    /// The ECS system remains the single owner of the run state.
    /// </summary>
    public class GameFlowActions : MonoBehaviour
    {
        public void StartRun() => Execute(flow => flow.StartRun());

        public void RestartRun() => Execute(flow => flow.RestartRun());

        public void ReturnToMenu() => Execute(flow => flow.ReturnToMenu());

        static void Execute(System.Action<GameFlowSystem> action)
        {
            World world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                Debug.LogWarning("GameFlowActions: default ECS world is not available; command ignored.", null);
                return;
            }

            GameFlowSystem flow = world.GetExistingSystemManaged<GameFlowSystem>();
            if (flow == null)
            {
                Debug.LogWarning("GameFlowActions: GameFlowSystem is not present in the default world; command ignored.", null);
                return;
            }

            action(flow);
        }
    }
}
