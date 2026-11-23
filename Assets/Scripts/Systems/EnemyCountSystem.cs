using Unity.Entities;

namespace Systems
{
    public struct CEnemyCount : IComponentData
    {
        public int Value;
    }
    
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial struct EnemyCountSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            Entity entity = state.EntityManager.CreateEntity();
            state.EntityManager.AddComponentData(entity, new CEnemyCount { Value = 0 });
        }
    }
}
