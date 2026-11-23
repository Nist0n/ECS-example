using Systems;
using TMPro;
using Unity.Entities;
using UnityEngine;

namespace MB
{
    public class EnemyCounterUI : MonoBehaviour
    {
        [SerializeField] private TMP_Text counterText;
        [SerializeField] private string format = "Врагов: {0}";

        private EntityManager _entityManager;
        private Entity _counterEntity;
        private bool _hasCounter;
        private int _lastCount = -1;
        
        private void Start()
        {
            FindCounterEntity();
        }

        private void LateUpdate()
        {
            if (!_hasCounter)
            {
                FindCounterEntity();
                if (!_hasCounter) return;
            }

            if (!_entityManager.Exists(_counterEntity)) return;

            CEnemyCount enemyCount = _entityManager.GetComponentData<CEnemyCount>(_counterEntity);
            if (enemyCount.Value == _lastCount) return;

            _lastCount = enemyCount.Value;
            Refresh(enemyCount.Value);
        }

        private void FindCounterEntity()
        {
            World world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;

            _entityManager = world.EntityManager;

            using EntityQuery query = _entityManager.CreateEntityQuery(ComponentType.ReadOnly<CEnemyCount>());
            _hasCounter = query.TryGetSingletonEntity<CEnemyCount>(out _counterEntity);
        }

        private void Refresh(int enemyCount)
        {
            if (!counterText) return;

            counterText.text = $"Врагов: {enemyCount}";
        }
    }
}
