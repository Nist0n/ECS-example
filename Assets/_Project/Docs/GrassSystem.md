# Система травы: состояния, анимации и срез

## Что уже есть в сцене

В `Assets/_Project/Scenes/SubScenes/Field.unity` лежит объект `GrassSpawner` с компонентом
`GrassSpawnerAuthoring`. В нём задаются:

| Поле | Смысл |
|---|---|
| `prefab` | префаб травинки (анимированный или статический) |
| `spawnHeight` | высота спавна по Y |
| `maxAlive` | лимит живых травинок (жёстко ограничен `FieldSettings.MaxGrassCount = 100000`) |
| `spawnPerStep` | сколько травинок спавнить за один FixedStep |
| `fleeRadius` | радиус, на котором травинка начинает убегать от косилки |
| `fleeExitMargin` | запас радиуса возврата в покой (гистерезис, чтобы не мигало на границе) |
| `minSpeed` / `maxSpeed` | скорость убегания травинки |
| `minScale` / `maxScale` | случайный масштаб травинки |
| `idleClipId` | индекс клипа покоя в списке `AnimationClipsAuthoring` префаба (по умолчанию 0) |
| `fleeClipId` | индекс клипа убегания в списке `AnimationClipsAuthoring` префаба (по умолчанию 1) |
| `transitionDuration` | длительность инерционного перехода между клипами, сек |
| `experiencePerTuft` | сколько опыта пишется в `GrassCutStats.PendingExperience` за срезанную травинку |

Чтобы добавить второй клип: откройте префаб травы, найдите `AnimationClipsAuthoring` и
добавьте клип в список. Порядок в списке = ID клипа. Если хотите другой порядок — поменяйте
`idleClipId`/`fleeClipId` у `GrassSpawner` в сцене. Пока клип один, переходы безопасно
клампятся к индексу 0 в `AnimationPlayerSystem`.

## Зона среза (создаёт пользователь)

`GrassCutSystem` работает только если в мире есть синглтон `GrassBladeZone`. Он запекается
компонентом-холдером `GrassBladeZoneAuthoring`.

Что сделать в `Field.unity` (SubScene):

1. Создайте пустой GameObject, например `GrassBladeZone`. Место на сцене значения не имеет:
   в рантайме зона всегда следует за косилкой и наследует её поворот.
2. Добавьте на него (или на отдельный объект) один из коллайдеров:
   `SphereCollider`, `BoxCollider` или `CapsuleCollider`. Размер/радиус коллайдера задаёт
   размер зоны среза.
3. **Снимите галочку включения с компонента Collider** (disabled). Коллайдер используется
   только как шаблон формы; включённый коллайдер в SubScene был бы запечён Unity Physics как
   статическое препятствие на своём месте в сцене. Baker предупредит об этом в консоли.
4. Добавьте на объект-холдер `GrassBladeZoneAuthoring`:
   * `bladeCollider` — перетащите объект с коллайдером (если коллайдер на том же объекте,
     можно оставить пустым);
   * `initialSize` — начальный множитель размера зоны (по умолчанию 1). Для будущих улучшений
     лопастей меняйте `GrassBladeZone.Size` в рантайме (синглтон), например
     `SystemAPI.GetSingletonRW<GrassBladeZone>().ValueRW.Size = newSize;`.
5. Если коллайдера/холдера в сцене нет — система среза просто не запускается, остальная трава
   работает.

## Состояния травинки

Каждая травинка имеет `Grass` и три enableable-компонента; включён ровно один:

| Состояние | Система (FixedStep) | Поведение |
|---|---|---|
| `GrassIdle` | `GrassIdleSystem` | стоит; если косилка ближе `fleeRadius` → включает `GrassFlee`, выключает `GrassIdle`, просит переход на `fleeClipId` |
| `GrassFlee` | `GrassFleeSystem` | бежит от косилки (и поворачивается «лицом» от неё по направлению убегания), обходя `ObstacleGridData.Blocked` (прямо → скольжение по X/Z → тангенс); дальше `fleeRadius + fleeExitMargin` → `GrassIdle` и переход на `idleClipId` |
| `GrassDead` | `GrassDeadSystem` | в том же кадре учитывается в `GrassCutStats` и сущность уничтожается (травинка исчезает) |

Перевод в `GrassDead` делает `GrassCutSystem`: любая живая травинка, попавшая в
`GrassBladeZone` (по XZ, с учётом поворота косилки), получает `GrassDead`, а `GrassIdle` и
`GrassFlee` выключаются.

`GrassCutSystem`, `GrassIdleSystem`, `GrassFleeSystem` и `GrassDeadSystem` идут в
`FixedStepSimulationSystemGroup` до физики в порядке:
`ChunkStream → GrassCut → GrassIdle → GrassFlee → GrassDead → Physics`.
Траву спавнит `ChunkStreamSystem` по чанкам (см. `Docs/WorldStreaming.md`): на каждый
загруженный чанк цель `ChunkStreamingSettings.GrassPerChunk`, при выгрузке чанка трава
уничтожается порциями, при возврате отрастает заново (бесконечный запас).

## Статистика и будущий опыт

Синглтон `GrassCutStats` создаётся в `CoreInitSystem`:

* `TotalCut` — общее число срезанных травинок за забег (для экрана статистики);
* `PendingExperience` — накопленный опыт за срезанную траву (`срезано × experiencePerTuft`),
  который будущая система опыта/уровней косилки должна забрать и обнулить.

## Спавн и рендер

`ChunkStreamSystem` один раз подготавливает runtime-префаб (не трогая ассет):

* убирает editor-only `EditorRenderData` (иначе инстансы видны в Scene view, но отсекаются
  Game-камерой);
* добавляет при необходимости `Grass`, `GrassIdle`, `GrassFlee`, `GrassDead`, включает
  `GrassIdle`, выключает остальные;
* если у префаба есть `AnimationState`/`AnimationTransition`, ставит стартовый клип
  `idleClipId` и сбрасывает переход.

Новые травинки наследуют всё это через `EntityManager.Instantiate` и получают случайные
позицию внутри своего чанка (вне blocked-клеток и не ближе 1 м к косилке), поворот, масштаб
и скорость. RNG чанка детерминирован от `RunState.Seed` и координаты чанка, поэтому при
возврате в чанк трава отрастает в тех же местах.
