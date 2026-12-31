# Состояние игры и кор-луп

Короткий справочник по фазам забега, жизни камней и UI-фасаду.

## Фазы

`RunState` (синглтон) хранит:

* `Phase` — `Menu`, `Playing`, `GameOver`;
* `RunTime` — накопительное время текущего забега;
* `Generation` — номер текущего забега (инкремент при каждом сбросе);
* `Rng` — детерминированный RNG текущего забега.

## Игровой цикл (GameFlowSystem)

`GameFlowSystem` (`Game.Core`, Initialization, `UpdateBefore(MowerSpawn)`) — владелец
фаз и команд:

* команды `StartRun`, `RestartRun`, `ReturnToMenu` — вызываются из UI через
  `GameFlowActions`;
* при смерти косилки (`MowerDead` включён или `MowerHealth.Current <= 0`) фаза
  переключается на `GameOver`;
* при `GameOver` и `AutoRestartDelay > 0` система ждёт `AutoRestartDelay` секунд и
  перезапускает забег автоматически; `AutoRestartDelay = 0` ждёт UI-кнопки.

Сброс забега происходит in-place: уничтожаются корни с `RunScoped` (косилка, камни,
препятствия, травинки), инкремент `RunState.Generation`, новый seed берётся из
`UnityEngine.Random` — так каждый забег получает свою раскладку поля. Препятствия
перегенерируются.

## Камни: контакт, урон, исчезновение, перерождение

* `RockContactSystem` — геометрический контакт: OBB косилки (размеры из
  `MowerSpawner.ColliderSize` и `LocalTransform`) против сферы камня. При касании
  ставит `Rock.HitMower = 1`.
* `RockLifecycleSystem` — вся жизнь камней:
  * камень в зоне косилки (после установки `HitMower`) получает урон `PrefabSpawner.Damage`
    (один раз) через `MowerDamageSystem.RequestDamage` и уничтожается;
  * камень по истечении `Rock.LifetimeRemaining` удаляется;
  * удалённые камни ставятся в очередь таймеров (`MinRespawnDelay`..`MaxRespawnDelay`)
    и перерождаются в случайную свободную точку вне экрана вокруг текущей позиции игрока;
  * живые + ожидающие ≤ `MaxAlive`.

Конфигурация камней — в `PrefabSpawnerAuthoring` (префаб, `Radius`, `SpawnHeight`,
`MinSpeed`/`MaxSpeed`, `Damage`, `MinRespawnDelay`/`MaxRespawnDelay`,
`MinLifetime`/`MaxLifetime`, `MaxAlive`). Дефолты: damage 10, respawn delay 2..4 с,
lifetime 18..28 с, maxAlive 30.

## UI-фасад

`GameFlowActions` (`Game.UI`) — компонент `MonoBehaviour` с методами:

* `StartRun()`
* `RestartRun()`
* `ReturnToMenu()`

Биндинг на кнопку:

```
Button (UnityEngine.UI) → OnClick → GameFlowActions.StartRun
```

Компонент опционален: добавляется пользователем на любой UI-объект.

## Авторинг

* `GameFlowAuthoring` (`Game.Authoring`) — опционален. Бакеры создают синглтон
  `GameFlowSettings { AutoRestartDelay, StartInMenu }`. Без него `CoreInitSystem`
  создаёт значения по умолчанию: `AutoRestartDelay = 1.5`, `StartInMenu = 0`.
