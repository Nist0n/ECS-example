# Бесконечный мир на чанках и перспективная камера

Кратко: поле больше не ограничено 80×80 м. Вокруг чанка игрока держится окно 5×5 чанков
(100×100 м). Чанки загружаются и выгружаются по мере движения, а всё, что было завязано на
ортографическую камеру, переведено на перспективную и её видимый четырёхугольник земли.

## 1. Что нужно сделать в сцене (руками, в редакторе)

Код не создаёт префабы и не меняет сцену. Настройка `Field.unity`:

1. **Создать префаб тайла земли** размером 20×20 м (по X и Z), пивот — в центре тайла,
   верх плоскости на `y = 0`. Можно взять старую плоскость, отмасштабированную под 20×20,
   и сохранить как префаб.
2. **Создать объект** в `Field.unity` (например, `ChunkStreaming`) и добавить на него
   компонент **`ChunkStreamingAuthoring`**:
   - `Ground Prefab` — префаб тайла земли (обязателен для визуала земли; без него будет
     предупреждение, земля не появится, но геймплей и кубы-препятствия работать будут);
   - `Obstacle Prefabs` — список префабов препятствий (опционально). Если список пуст,
     система сама делает процедурные коричневые кубы 1.5–2.6 м, как раньше;
   - `Obstacles Per Chunk` — сколько препятствий на чанк (по умолчанию 2 ≈ прежней
     плотности 28 на 80×80 м);
   - `Obstacle Half Extent` — half-extent для сетки поиска пути у **префабных** препятствий
     (префаб должен вписываться в квадрат такого half-размера вокруг пивота; по умолчанию
     0.75 м). Для кубов-заглушек half-extent считается из их случайного размера;
   - `Grass Per Chunk` — цель по траве на чанк (по умолчанию 4000); общий потолок всё ещё
     `GrassSpawnerAuthoring.maxAlive` (и `FieldSettings.MaxGrassCount`).
3. **Старую плоскость-подложку 80×80 м** в `Field.unity` можно удалить/выключить — землю
   теперь дают чанки. `ChunkStreamingAuthoring` можно добавить на тот же объект, где уже
   висит `PrefabSpawnerAuthoring`/`GrassSpawnerAuthoring`, или на отдельный.
4. Камера `Main Camera` с `CameraRig` — ничего добавлять не нужно, `CameraRig` сам включает
   `orthographic = false` и ставит `fieldOfView` из ECS.

Если `ChunkStreamingAuthoring` в сцене нет вообще, `ChunkStreamingBootstrapSystem` создаст
настройки по умолчанию (кубы-препятствия, без префаба земли) и напишет предупреждение.

### Требования к префабам

- **Тайл земли**: 20×20 м, пивот в центре, верх на `y = 0`. Инстанцируется в центр чанка
  (`chunkCoord * 20 + (10, 0, 10)`), поворот и масштаб префаба сохраняются.
- **Препятствия**: любые префабы (камни, деревья). Инстанцируются в случайную точку внутри
  чанка с случайным поворотом вокруг Y. Коллайдеры/рендеры — из префаба; для пути
  используется `Obstacle Half Extent` из настроек. Препятствия не выходят за границы чанка
  и не ставятся ближе 10 м к точке спавна косилки.
- Префабы должны быть обычными Unity-префабами (baked entities через SubScene), как и
  остальные префабы проекта (`MowerSpawner`, `GrassSpawner`, `PrefabSpawner`).

## 2. Как это устроено

### Камера (перспектива)

- `FieldSettings`: `CameraFieldOfView = 48°`, `CameraDistance = 20 м`,
  `CameraPitchDegrees = 55°`, `CameraTargetHeight = 0.6 м`.
- `CameraSystem` (Presentation) каждый кадр считает:
  - `CameraRigState { Position, Rotation, FieldOfView }` — камера смотрит строго на косилку
    (цель = корень косилки + 0.6 м), наклон только вокруг X;
  - `CameraViewState` — четырёхугольник земли, который видит камера: 4 угла экрана
    проецируются лучом на `y = 0` (`CameraViewMath.Build`). Пока камера ни разу не
    обновилась, `Valid == 0` и `CameraViewMath.Contains` считает всё видимым.
- `CameraRig` (MonoBehaviour) выставляет `orthographic = false`, `fieldOfView`, near/far,
  позицию и поворот из `CameraRigState`.
- Потребители видимого четырёхугольника:
  - `AnimationPlayerSystem` (`GrassAnimationJob`) — трава анимируется, только если внутри
    четырёхугольника с запасом 3 м (раз в 4 кадра, `GrassAnimationStride = 4`);
  - `RockLifecycleSystem` — камни спавнятся в кольце снаружи четырёхугольника (от
    максимального расстояния до угла + 3 м), внутри загруженного окна и не в blocked-клетке.

### Чанки и окно

- `FieldSettings.ChunkSize = 20 м` (40 клеток по 0.5 м), `ChunkLoadRadius = 2` →
  окно 5×5 чанков = 100×100 м = 200×200 клеток (40 000 клеток, одна и та же сетка всё время).
- `ChunkStreamingBootstrapSystem` (Initialization, после `MowerSpawn`) один раз создаёт
  `ObstacleGridData` (оконная сетка) и при необходимости дефолтные `ChunkStreamingSettings`.
- `ChunkStreamSystem` (FixedStep, первым, до камней/flow field/физики):
  1. Если игрок перешёл в новый чанк — окно сдвигается: сетка очищается, препятствия всех
     ещё загруженных чанков переписываются в новые координаты, `GridVersion++`,
     `FlowValid = 0`.
  2. Чанки вне радиуса нагрузки начинают выгружаться: клетки очищаются и `ChunkLoaded = 0`,
     земля и препятствия уничтожаются сразу, трава — порциями (бюджет 2500 сущностей за шаг),
     чтобы на границе чанка не было фриза.
  3. Недостающие чанки грузятся по 2 за шаг, начиная с ближайших: тайл земли, детерминированные
     препятствия (RNG = `hash(RunState.Seed, coord, соль)`), запись клеток в сетку.
  4. Трава: активна только у чанков, пересекающих видимую трапецию камеры (`CameraViewState`)
     с запасом на активацию 3 м и на деактивацию 12 м (гистерезис). Чанк за пределами этого
     запаса постепенно выгружает свою траву тем же бюджетом `UnloadEntitiesPerStep`, освобождая
     глобальный потолок. У активного чанка цель `GrassPerChunk`; бюджет
     `GrassSpawner.SpawnPerStep` распределяется по принципу water-filling — сначала чанку с
     наименьшим отношением `Spawned/Target`, поэтому все видимые чанки заполняются равномерно
     (а не только ближайший). Потолок `min(GrassSpawner.MaxAlive, FieldSettings.MaxGrassCount)`.
     При деактивации/выгрузке RNG чанка сбрасывается, поэтому возврат в чанк даёт ту же траву
     (бесконечный запас).
- `FlowFieldSystem` пересчитывает flow field по текущему окну, когда игрок сменил клетку или
  изменился `GridVersion`.
- `RockLifecycleSystem`: камень, попавший в выгруженный чанк, уничтожается и встаёт в общую
  очередь перерождения (`MinRespawnDelay`..`MaxRespawnDelay`) — камни восполняются постепенно
  на загруженных чанках вне камеры. Живые + ожидающие по-прежнему ≤ `MaxAlive`.
- `GameFlowSystem.ResetRun` уничтожает всё с `RunScoped` (включая чанковую землю, препятствия
  и траву), `ChunkStreamSystem` по новой `RunState.Generation` сбрасывает карту чанков и
  заново грузит стартовое окно; `RunState.Seed` обновляется вместе с seed.

### Файлы

- `Scripts/Game.Core/Components/Field/FieldSettings.cs` — константы мира/камеры/чанков.
- `Scripts/Game.Core/Components/Presentation/CameraViewState.cs` — `CameraViewState`,
  `CameraViewMath`.
- `Scripts/Game.Core/Components/World/ChunkComponents.cs` — `ChunkCoord`,
  `ChunkStreamingSettings`, `ChunkObstaclePrefab`, `ChunkMath`.
- `Scripts/Game.Core/System/World/ChunkStreamSystem.cs` — стриминг, сетка, трава.
- `Scripts/Game.Core/System/Initialization/ChunkStreamingBootstrapSystem.cs` — bootstrap.
- `Scripts/Game.Authoring/World/ChunkStreamingAuthoring.cs` — холдер настроек/префабов.
- Удалены: `ObstacleSpawnSystem`, `ObstacleGridBuildSystem`, `GrassSpawnSystem` (заменены
  чанковым стримером).

## 3. Тюнинг

- `ChunkStreamSystem`: `LoadChunksPerStep = 2`, `UnloadEntitiesPerStep = 2500`,
  `ObstacleEdgeMargin = 1.5`, `ObstacleGap = 2`, `SpawnClearance = 10`.
- `GrassPerChunk` и `GrassSpawner.SpawnPerStep` вместе задают скорость заполнения травы,
  а `GrassSpawner.MaxAlive` — сколько всего травы может жить одновременно. Трава равномерно
  делится между видимыми чанками: если камера видит ~4 чанка, при `GrassPerChunk = 1000` и
  `MaxAlive = 3000` каждый получит ~750 травинок. Чтобы каждый видимый чанк был заполнен
  полностью, ставьте `MaxAlive` примерно `GrassPerChunk × число видимых чанков` (например,
  5000–6000), либо уменьшите `GrassPerChunk`.
- Если камера станет сильно шире или наклонится сильнее, увеличьте `CameraDistance`/FOV в
  `FieldSettings`; окно 100×100 м при текущих параметрах даёт большой запас за пределами
  видимой области.
