using Authoring;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace Systems
{
    public partial struct SpawnerSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<EnemiesHolder>();
            state.RequireForUpdate<CEnemiesHolder>();

            // Явно требуем и рантайм-компонент. Без этой строки система тихо
            // отключилась бы (finished == true) если бейкер не успел запечь
            // CSpawnerRuntime — например при входе в Play Mode посреди компиляции.
            state.RequireForUpdate<CSpawner>();
            state.RequireForUpdate<CSpawnerRuntime>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            ref BlobArray<CEnemyType> queue = ref SystemAPI.GetSingleton<EnemiesHolder>().EnemiesReference.Value.BlobEnemies;
        
            CEnemiesHolder prefabs = SystemAPI.GetSingleton<CEnemiesHolder>();
            
            EntityCommandBuffer ecb = new  EntityCommandBuffer(Allocator.Temp);

            bool finished = true;

            foreach (var (spawner, runtime) in
                     SystemAPI.Query<RefRW<CSpawner>, RefRW<CSpawnerRuntime>>())
            {
                int index = runtime.ValueRO.SpawnedCount;

                if (index >= queue.Length) continue;

                finished = false;

                runtime.ValueRW.Timer -= SystemAPI.Time.DeltaTime;
                if (runtime.ValueRW.Timer > 0f) continue;

                EnemyTypes type = queue[index].EnemyType;
                Entity prefab;
                if (type == EnemyTypes.Melee) prefab = prefabs.MeleePrefab;
                else if (type == EnemyTypes.Green) prefab = prefabs.GreenPrefab;
                else prefab = prefabs.RangedPrefab;

                if (prefab != Entity.Null)
                {
                    float3 min = math.min(spawner.ValueRO.SpawnBound1, spawner.ValueRO.SpawnBound2);
                    float3 max = math.max(spawner.ValueRO.SpawnBound1, spawner.ValueRO.SpawnBound2);

                    Spawn(ecb, prefab, runtime.ValueRW.Rng.NextFloat3(min, max));
                }

                runtime.ValueRW.SpawnedCount++;
                runtime.ValueRW.Timer = math.max(spawner.ValueRO.SpawnCooldown, 0f);
            }
            
            ecb.Playback(state.EntityManager);
        
            if (finished) state.Enabled = false;
        }

        private static void Spawn(EntityCommandBuffer ecb, Entity prefab, float3 position)
        {
            Entity instance = ecb.Instantiate(prefab);

            ecb.SetComponent(instance, LocalTransform.FromPosition(position));
            ecb.SetComponent(instance, new PhysicsVelocity { Linear = float3.zero, Angular = float3.zero });
        }
    }
}