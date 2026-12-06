using Authoring;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace Systems
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(UnitMoverSystem))]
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

            // Счётчик создаётся EnemyCountSystem при старте мира.
            state.RequireForUpdate<CEnemyCount>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            // We read LocalTransform of prefabs on the main thread via ComponentLookup,
            // so wait for jobs (e.g. UnitMoverJob) that still write it.
            state.Dependency.Complete();

            ref BlobArray<CEnemyType> queue = ref SystemAPI.GetSingleton<EnemiesHolder>().EnemiesReference.Value.BlobEnemies;
        
            CEnemiesHolder prefabs = SystemAPI.GetSingleton<CEnemiesHolder>();

            Entity counterEntity = SystemAPI.GetSingletonEntity<CEnemyCount>();
            CEnemyCount counter = SystemAPI.GetSingleton<CEnemyCount>();

            EntityCommandBuffer ecb = new  EntityCommandBuffer(Allocator.Temp);

            ComponentLookup<LocalTransform> prefabTransforms =
                SystemAPI.GetComponentLookup<LocalTransform>(true);
            ComponentLookup<CClipAnimation> prefabAnimations =
                SystemAPI.GetComponentLookup<CClipAnimation>(true);

            bool finished = true;
            int spawned = 0;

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
                else if (type == EnemyTypes.Purple) prefab = prefabs.PurplePrefab;
                else if (type == EnemyTypes.Yellow) prefab = prefabs.YellowPrefab;
                else prefab = prefabs.RangedPrefab;

                if (prefab != Entity.Null)
                {
                    float3 min = math.min(spawner.ValueRO.SpawnBound1, spawner.ValueRO.SpawnBound2);
                    float3 max = math.max(spawner.ValueRO.SpawnBound1, spawner.ValueRO.SpawnBound2);

                    float3 position = runtime.ValueRW.Rng.NextFloat3(min, max);
                    float phase = runtime.ValueRW.Rng.NextFloat(0f, 10f);
                    Spawn(ecb, prefab, position, phase, prefabTransforms, prefabAnimations);
                    spawned++;
                }

                runtime.ValueRW.SpawnedCount++;
                runtime.ValueRW.Timer = math.max(spawner.ValueRO.SpawnCooldown, 0f);
            }
            
            ecb.Playback(state.EntityManager);

            if (spawned > 0)
            {
                counter.Value += spawned;
                SystemAPI.SetComponent(counterEntity, counter);
            }
        
            if (finished) state.Enabled = false;
        }

        private static void Spawn(
            EntityCommandBuffer ecb,
            Entity prefab,
            float3 position,
            float phase,
            ComponentLookup<LocalTransform> prefabTransforms,
            ComponentLookup<CClipAnimation> prefabAnimations)
        {
            Entity instance = ecb.Instantiate(prefab);

            // FromPosition() would reset rotation and scale; keep the prefab values instead.
            LocalTransform transform = prefabTransforms[prefab];
            ecb.SetComponent(instance, transform.WithPosition(position));

            // Give each instance a different starting pose so they don't animate in lockstep.
            if (prefabAnimations.TryGetComponent(prefab, out CClipAnimation animation)
                && animation.Set.IsCreated && animation.Set.Value.Clips.Length > 0)
            {
                float duration = math.max(animation.Set.Value.Clips[0].Duration, 0.001f);
                animation.Time = math.fmod(phase, duration);
                animation.Blend = 1f;
                ecb.SetComponent(instance, animation);
            }

            ecb.SetComponent(instance, new PhysicsVelocity { Linear = float3.zero, Angular = float3.zero });
        }
    }
}
