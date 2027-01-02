# AGENTS.md — Lawnmower Survivors («Газонокосилка: Выживание»)

Подробное описание текущей упрощённой архитектуры MVP-среза и алгоритмов. Источник истины
по геймплею — диздок `Диздок газонокос.txt`; по стеку — `Стек.txt`.

## Обязательные правила (объекты, префабы, сцена)

* **Не создавать и не изменять префабы/объекты сцены кодом.** Нельзя генерировать префабы,
  меши, материалы, дочерние объекты или компоненты в пользовательских ассетах и сценах
  скриптами/Editor-кодом. Все объекты, которые должны появляться, взаимодействовать, иметь
  коллайдеры/рендереры и т.д., создаёт и добавляет в сцену/префаб только пользователь.
* Если системе нужен объект (префаб, коллайдер, зона, точка и т.п.), допустимы два варианта:
  1. сделать **Holder** — authoring-компонент с полем-ссылкой (`public GameObject prefab`,
     `public Collider bladeCollider` и т.п.), который пользователь заполняет в инспекторе;
  2. написать пользователю (в ответе и/или в `Assets/_Project/Docs/`) точную справку: какой
     компонент на какой объект добавить, какие поля заполнить и куда объект положить на сцене.
* Компоненты данных ECS и системы могут добавляться к сущностям в рантайме (это логика мира),
  но это не должно требовать ручного редактирования ассетов пользователя кодом.
* Любой Holder должен безопасно переживать отсутствие назначенного объекта: писать
  предупреждение в baker/системе и не ломать остальной мир.

## Стек

| Компонент | Версия |
|---|---|
| Unity | 6000.3.25f1 |
| Entities | 1.4.8 |
| Entities Graphics | 1.4.21 |
| Unity Physics | 1.4.7 |
| Input System | 1.20.0 |
| URP | 17.3.0 |
| Latios Framework | Kinemation + Mecanim V2 (git-пакет) |

## Принципы (намеренно просто)

* Мир создаётся `LatiosBootstrap` (`ICustomBootstrap`) по минимальному варианту
  `Transforms – Injection Workflow`: это `LatiosWorld`, в который встроены стандартные
  системы Unity Entities и установлены Kinemation + Mecanim V2. Отдельной сборки
  `Game.Bootstrap` нет. В сборке `LatiosBootstrap` обязательно определено
  `LATIOS_TRANSFORMS_UNITY` (иначе `#error` при компиляции).
* Никаких кастомных групп систем. Используются только встроенные группы:
  * `InitializationSystemGroup` — однократная инициализация, подготовка чанкового мира;
  * `FixedStepSimulationSystemGroup` — вся игровая логика и физика (60 Гц);
  * `SimulationSystemGroup` (встроенный `TransformSystemGroup` → `AnimationPlayerSystem`;
    `ExposedSkeletonAnimationSystem` идёт до `TransformSystemGroup`);
  * `PresentationSystemGroup` — камера.
* Порядок систем задаётся явно через `[UpdateBefore]` / `[UpdateAfter]` внутри встроенных групп.
* Вся логика до физики стоит с `[UpdateBefore(typeof(PhysicsSystemGroup))]`.
* Structural changes — напрямую через `EntityManager` (масштабы MVP небольшие). Пулы и
  ECB-конвейеры не используются. Исключение — состояния травы: они реализованы через
  enableable-компоненты (`GrassIdle`/`GrassFlee`/`GrassDead`), которые переключаются без
  структурных изменений.
* Burst — в горячих системах (flow field, движение камней, управление игроком,
  сэмплирование анимаций). Managed-код допустим в воде, спавне с рендер-ресурсами и
  мосте камеры.
* Сборки:
  * `Game.Core` — компоненты + системы, включая `AnimationPlayerSystem`, `RockLifecycleSystem`
    и `ChunkStreamSystem` (бесконечный мир на чанках);
  * `Game.Presentation` — `CameraRig`;
  * `Game.Authoring` — авторские MonoBehaviour и baker'ы анимации (`AnimationClipsAuthoring`,
    `AnimationStateAuthoring`, `AnimationTransitionAuthoring`), спавна (`PrefabSpawnerAuthoring`,
    `GrassSpawnerAuthoring`), зоны среза травы (`GrassBladeZoneAuthoring`), чанков
    (`ChunkStreamingAuthoring`) и опциональный `GameFlowAuthoring`;
  * `LatiosBootstrap` — `ICustomBootstrap` / `ICustomBakingBootstrap` / `ICustomEditorBootstrap`
    для Kinemation + Mecanim V2;
  * `Game.UI` — `GameFlowActions` (фасад кнопок над `GameFlowSystem`), `StartGameLoader`
    (асинхронная загрузка `Main` с экраном загрузки), `LoadingScreen`, `QuitGameButton`.

## Сцены и запуск

* `Assets/_Project/Scenes/StartMenu.unity` — первая сцена: кнопки Start/Exit. Кнопка Start
  (с `StartGameLoader`) асинхронно загружает `Main` за экраном загрузки (заголовок,
  этап, процент, полоса progress; минимум `minimumDisplaySeconds = 2` с); кнопка Exit —
  выход (в Editor: остановить Play Mode, в билде: `Application.Quit()`).
* `Assets/_Project/Scenes/Main.unity` — основная сцена: камера (`Main Camera` с
  `CameraRig`), свет, объект `SubScene` со ссылкой на `Field.unity` и `AutoLoadScene: 0`.
* `Assets/_Project/Scenes/SubScenes/Field.unity` — SubScene (в Build Settings не входит):
  `PhysicsStep`, объект с
  `PrefabSpawnerAuthoring` (камни), объект с `GrassSpawnerAuthoring` (трава), объект с
  `MowerSpawnerAuthoring` (префаб косилки; пользователь добавляет его сам — см.
  `Assets/_Project/Docs/MowerSystem.md`) и объект с `ChunkStreamingAuthoring` (префаб тайла
  земли, опциональные префабы препятствий, плотности; см. `Docs/WorldStreaming.md`). Поле
  бесконечное: земля, препятствия и трава создаются чанками вокруг игрока, старую
  плоскость-подложку 80×80 можно удалить. Зона среза травы вынесена в префаб косилки
  (`GrassBladeZoneAuthoring` на дочернем объекте с выключенным коллайдером).
* `Field.unity` — SubScene с `AutoLoadScene: 0`: в Build Settings его нет (только
  `StartMenu` и `Main`). `StartGameLoader` после активации `Main` находит `SubScene` в
  активной сцене и вызывает `SceneSystem.LoadSceneAsync(world.Unmanaged, subScene.SceneGUID)`,
  поэтому трава/чанки стримятся сразу после активации `Main`, а камни (Rock) — только
  после исчезновения экрана загрузки (первый спавн отложен на ~2 с:
  `FirstSpawnDelay = 2`). Пока `Field` не застримится — и пока вообще нет
  зарегистрированного SubScene (активна `StartMenu`), — системы инициализации ждут
  (`SubSceneStreaming.IsStreamingPending`), не создавая фолбэки и дубли синглтонов.
* При входе в Play Mode `LatiosBootstrap` создаёт default world и поднимает системы
  Kinemation/Mecanim, а Unity Entities — все системы из `Game.Core`. `CameraRig.Start()`
  находит `Camera.main`, включает перспективу (`orthographic = false`), задаёт фон и кэширует
  query на `CameraRigState`.
* Первый кадр: `InitializationSystemGroup` последовательно выполняет
  `CoreInit → GameFlow → MowerSpawn → ChunkStreamingBootstrap`.
  Далее каждый FixedStep (60 Гц) идёт игровой цикл, в Simulation до трансформов
  сэмплируются exposed-скелеты, после трансформов — optimized-анимации, а в Presentation
  обновляется камера.
* Подробное описание анимации, спавна префаба и Latios-шейдера —
  `Assets/_Project/Docs/LatiosAnimationAndSkinning.md`.
* Подробное описание фаз, кор-лупа, камней и UI-фасада —
  `Assets/_Project/Docs/RunLoopAndRocks.md`.

## Константы поля и камеры

`Game.Core.Components.FieldSettings`:

| Константа | Значение | Смысл |
|---|---|---|
| `CellSize` | 0.5 | размер клетки сетки поиска пути |
| `RockRadius` | 0.5 | радиус камня-заглушки (расширение препятствий на сетке) |
| `CameraFieldOfView` | 48 | вертикальный FOV перспективной камеры |
| `CameraDistance` | 20 | расстояние от камеры до точки взгляда на косилке |
| `CameraTargetHeight` | 0.6 | высота точки взгляда над корнем косилки |
| `CameraPitchDegrees` | 55 | наклон камеры вниз (90 = строго сверху) |
| `MaxGrassCount` | 100000 | глобальный потолок живой травы по всем загруженным чанкам |
| `ChunkSize` | 20 | сторона чанка, м (40 клеток) |
| `ChunkLoadRadius` | 2 | радиус загрузки чанков вокруг чанка игрока (окно 5×5 = 100×100 м) |
| `WindowChunksPerAxis` | 5 | чанков в окне по оси |
| `CellsPerChunkAxis` | 40 | клеток в чанке по оси |
| `WindowCellsPerAxis` | 200 | клеток в оконной сетке по оси |
| `WindowCellCount` | 40000 | всего клеток в оконной сетке |

## Компоненты

| Компонент | Где | Назначение |
|---|---|---|
| `RunState` | синглтон | фаза забега (`Menu`/`Playing`/`GameOver`), время, `Generation`, RNG, `Seed` |
| `PlayerTag` | игрок | маркер косилки |
| `PlayerIntent` | синглтон | ввод (Move, DashPressed) |
| `MowerStats` | игрок | скорость/рывок (задел под улучшения) |
| `DashState` | игрок | состояние рывка |
| `MowerSpawner` | синглтон | префаб косилки, точка спавна, тюнинг движения/урона/анимаций (из `MowerSpawnerAuthoring`) |
| `MowerIdle` / `MowerMove` / `MowerDamaged` / `MowerDead` | косилка | enableable-состояния (включено ровно одно) |
| `MowerStateData` | косилка | `JustEntered` (точка входа состояния) и таймер `DamagedRemaining` |
| `MowerHealth` | косилка | текущее/максимальное здоровье |
| `MowerStateRequests` | косилка | флаги `Damage`/`Death` от `MowerDamageSystem` к системам состояний |
| `MowerDamageRequest` | буфер косилки | запросы урона от любых систем (`MowerDamageSystem.RequestDamage`) |
| `MowerStateEvent` | буфер косилки | события входа в состояние для `MowerStateFeedbackSystem` |
| `Rock` | заспавненная сущность | радиус, скорость, точка спавна; маркер для лимита `MaxAlive`;
  `LifetimeRemaining` (таймер до перерождения), `HitMower` (урон от контакта с косилкой) |
| `GridObstacle` | препятствие | half-extent препятствия (информативно; клетки уже записаны в сетку) |
| `ObstacleGridData` | синглтон | оконная сетка 200×200: `Blocked`, `Flow`, `ChunkLoaded`, `WindowMinChunk`, `GridVersion`, клетка игрока |
| `ChunkCoord` | корень чанка/контент | координата чанка (земля, препятствия, трава) |
| `ChunkStreamingSettings` | синглтон | префаб тайла земли, `GrassPerChunk`, `ObstaclesPerChunk`, `ObstacleHalfExtent` (из `ChunkStreamingAuthoring` или дефолты) |
| `ChunkObstaclePrefab` | буфер настроек | опциональные префабы препятствий; пусто → процедурные кубы |
| `CameraRigState` | синглтон | позиция/поворот/FOV перспективной камеры для `CameraRig` |
| `CameraViewState` | синглтон | четырёхугольник земли, который видит перспективная камера (`Corner0..3`, границы, `MaxRadius`, `Valid`) |
| `PrefabSpawner` | синглтон | ссылка на prefab и параметры спавна: `Damage`, `MinRespawnDelay`,
  `MaxRespawnDelay`, `MinLifetime`, `MaxLifetime` (прежние дефолты lifetime 18–28 с) |
| `RunScoped` | компонент корня | пометка сущностей забега: при смене `RunState.Generation` их уничтожают |
| `GameFlowSettings` | синглтон | `AutoRestartDelay` (0 = ждать UI), старт сразу в `Menu` |
| `AnimationClipsHolder` | анимированная сущность | `BlobAssetReference<SkeletonClipSetBlob>` с клипами |
| `AnimationState` | анимированная сущность | текущий клип, время, скорость |
| `AnimationTransition` | анимированная сущность | состояние инерционного перехода между клипами |
| `Grass` | травинка | маркер + `Speed` (движение напрямую через `LocalTransform`) |
| `GrassSpawner` | синглтон | префаб травы, лимиты, радиус/скорость побега, ID клипов покоя/побега, XP за травинку |
| `GrassIdle` / `GrassFlee` / `GrassDead` | травинка | enableable-состояния (включено ровно одно) |
| `GrassCutStats` | синглтон | `TotalCut` (статистика) и `PendingExperience` (для будущего опыта косилки) |
| `GrassBladeZone` | синглтон | форма зоны среза (из `GrassBladeZoneAuthoring`), `Size` — множитель для улучшений |

## Системы и порядок кадра

```
Initialization:  CoreInit → GameFlow → MowerSpawn → ChunkStreamingBootstrap
FixedStep:       ChunkStream → InputGather → RockContact → RockLifecycle → MowerDamage
                 → MowerIdle → MowerMove → MowerDamaged → MowerDead → MowerStateFeedback
                 → FlowField → RockMove → GrassCut → GrassIdle → GrassFlee → GrassDead
                 → Physics
Simulation:      TransformSystemGroup → AnimationPlayer → ...
Presentation:    CameraSystem → CameraRig (LateUpdate)
```

### Initialization

1. `CoreInitSystem` (`OrderFirst`) — создаёт синглтоны `RunState` (фаза из
   `GameFlowSettings.StartInMenu`, seed берётся из `UnityEngine.Random` и пишется в `Rng` и
   `Seed`), `PlayerIntent`, `CameraRigState`, `CameraViewState`.
1.5. `GameFlowSystem` (managed, `UpdateBefore(MowerSpawn)`) — владелец фаз/команд:
   обрабатывает команды `StartRun` / `RestartRun` / `ReturnToMenu` (вызываются из UI
   через `GameFlowActions`), ловит смерть косилки (`MowerDead` / `MowerHealth.Current <= 0`)
   и переключает фазу на `GameOver`, плюс автоперезапуск по `GameFlowSettings.AutoRestartDelay`
   (0 = ждать UI-кнопки). При сбросе запуска (`RestartRun`/`StartRun`/`ReturnToMenu`) или
   автоперезапуске стираются все сущности с `RunScoped` (корни косилки, камни, препятствия,
   травинки), пересоздаётся мир забега с новым `RunState.Generation` и новым seed;
   препятствия перегенерируются. Детали — раздел «Состояние игры и кор-луп».
2. `MowerSpawnSystem` — инстанцирует префаб косилки, назначенный в `MowerSpawnerAuthoring`
   (`MowerSpawner.Prefab`), и добавляет на корень геймплей: `PlayerTag`, `MowerStats`,
   `DashState`, `MowerHealth`, `MowerStateRequests`, `MowerStateData`, буферы
   `MowerDamageRequest`/`MowerStateEvent`, четыре состояния (включён `MowerIdle`),
   `AnimationState` (стартовый клип покоя) и динамическое тело Unity Physics (BoxCollider
   `ColliderSize`, gravity 0, масса 1000). Один раз готовит runtime-префаб: убирает
   editor-only `EditorRenderData` и лишние физические компоненты с дочерних объектов
   (например, запечённый MeshCollider скина). Без `MowerSpawner` в мире пишет предупреждение
   и не спавнит; сам префаб/объекты сцены код не создаёт.
3. `ChunkStreamingBootstrapSystem` — `UpdateAfter(MowerSpawn)` — однократная подготовка
   бесконечного мира: если нет запечённого `ChunkStreamingSettings` (нет
   `ChunkStreamingAuthoring` в сцене), создаёт дефолтный синглтон (+буфер префабов препятствий)
   и пишет предупреждение; создаёт синглтон `ObstacleGridData` с постоянными массивами
   оконной сетки 200×200 (`Blocked`, `Flow = 255`, `ChunkLoaded = 0`, `WindowMinChunk =
   int.MinValue`, `GridVersion = 0`). Владеет массивами и освобождает их в `OnDestroy`.
   Сами чанки грузит `ChunkStreamSystem` в FixedStep (по бюджету в несколько шагов).
4. `ChunkStreamSystem` (managed, FixedStep, см. `Docs/WorldStreaming.md`) — бесконечный мир:
   * окно 5×5 чанков (20 м → 100×100 м) вокруг чанка игрока; при смене чанка окно
     сдвигается: сетка очищается, препятствия оставшихся загруженными чанков переписываются
     в новые координаты, `GridVersion++`, `FlowValid = 0`;
   * загрузка (до 2 чанков/шаг, ближайшие первыми): префаб тайла земли из холдера +
     детерминированные препятствия (RNG = hash(`RunState.Seed`, координата чанка, соль)):
     цвет/без теней кубы 1.5–2.6 м как fallback, либо префабы из
     `ChunkStreamingAuthoring.obstaclePrefabs`; зазор ≥ 2 м между препятствиями чанка,
     свободная зона ≥ 10 м вокруг точки спавна косилки; клетки блокируются с расширением
     на `RockRadius` (центр клетки внутри AABB препятствия + `RockRadius`);
   * выгрузка: очистка клеток и `ChunkLoaded`, немедленное уничтожение земли и препятствий,
     трава чанка уничтожается порциями (бюджет `UnloadEntitiesPerStep`, чтобы не было
     фриза на границе чанка);
   * трава: активна только у чанков, пересекающих видимую трапецию камеры (`CameraViewState`,
     запас 3 м на активацию и 12 м на деактивацию); ушедшие из вида чанки постепенно
     выгружают траву тем же бюджетом `UnloadEntitiesPerStep`. У активного чанка цель
     `GrassPerChunk`; бюджет `GrassSpawner.SpawnPerStep` распределяется по наименьшему
     отношению `Spawned/Target` (water-filling), чтобы все видимые чанки заполнялись
     равномерно; глобальный потолок `min(GrassSpawner.MaxAlive, MaxGrassCount)`. При
     деактивации/выгрузке RNG чанка сбрасывается, поэтому при возврате трава отрастает
     заново (бесконечный запас).

### FixedStep (до `PhysicsSystemGroup`)

0. `ChunkStreamSystem` — см. выше (стриминг чанков, оконная сетка, трава). Идёт первым, чтобы
   сетка и `ChunkLoaded` были актуальны для камней, flow field и травы в этом же шаге.
1. `InputGatherSystem` — читает WASD/стрелки (Input System, fallback — legacy Input Manager),
   нормализует вектор (диагональ = полная скорость) и пишет `PlayerIntent.Move`; вне фазы
   `Playing` обнуляет ввод.
1.5. `RockContactSystem` — геометрический контакт (OBB косилки vs сфера камня, размеры из
   `MowerSpawner.ColliderSize` и `LocalTransform`): при касании ставит `Rock.HitMower = 1`.
1.75. `RockLifecycleSystem` (managed) — вся жизнь камней: по `Rock.HitMower` и
   `Rock.LifetimeRemaining` камни с контактом с косилкой получают урон (`spawner.Damage`)
   и уничтожаются; камни по истечении жизни, а также камни, чей чанк выгружен
   (`!ObstacleGridData.IsChunkLoaded(ChunkOf(pos))`), удаляются; удалённые камни ставятся в
   очередь таймеров (`MinRespawnDelay`/`MaxRespawnDelay`) и перерождаются постепенно в
   случайную свободную загруженную клетку вне видимой перспективной камеры
   (`CameraViewState`: кольцо от максимального расстояния до угла четырёхугольника земли);
   плюс первичный спавн и лимит `MaxAlive` (живые + ожидающие ≤ `MaxAlive`).
2. Машина состояний косилки (enableable-компоненты `MowerIdle`/`MowerMove`/`MowerDamaged`/
   `MowerDead`, включён ровно один; подробно — `Assets/_Project/Docs/MowerSystem.md`):
   * `MowerDamageSystem` (managed) — потребляет буфер `MowerDamageRequest`, списывает
     `MowerHealth` и выставляет `MowerStateRequests.Damage` или `.Death`;
   * `MowerIdleSystem` — скорость 0; ввод → `MowerMove`; запрос урона → `MowerDamaged`;
     смерть → `MowerDead`; при входе просит клип `IdleClipID`;
   * `MowerMoveSystem` — поворот на 8 направлений (`SnapTo8Directions`) с учётом
     `ModelRotationOffset`, `PhysicsVelocity.Linear = dir * MowerStats.MoveSpeed`;
     ввод → `MowerMove`, нет ввода → `MowerIdle`, урон/смерть → соответствующие состояния;
     при входе просит клип `MoveClipID`;
   * `MowerDamagedSystem` — скорость `MowerStats.MoveSpeed * DamageSlowMultiplier` (по
     умолчанию 50%) в течение `DamageSlowDuration` (1 с), анимация движения; повторный урон
     обновляет таймер и заново проходит точку входа; по истечении → `MowerMove` или `MowerIdle`;
   * `MowerDeadSystem` — скорость 0, ввод игнорируется;
   * `MowerStateFeedbackSystem` (managed) — читает `MowerStateEvent` и вызывает
     `OnMowerStateEntered(MowerState)` — единая точка входа для звуков/эффектов/хуков.
     Конец игры (фаза `GameOver`) обрабатывается `GameFlowSystem`, а не здесь.
   * Переходы делаются только переключением enableable-битов в Burst-джобах (однопоточный
     `Schedule`); флаг входа и таймер лежат в отдельном `MowerStateData`, чтобы не было
     aliasing `ComponentLookup` и `ref`-компонента одного типа.
3. `FlowFieldSystem` — общий flow field (Dijkstra, 8 соседей) от клетки игрока по текущему
   окну 200×200. Пересчитывается при смене клетки игрока или при изменении
   `ObstacleGridData.GridVersion` (сдвиг окна, загрузка/выгрузка чанка, новые препятствия).
4. `RockMoveSystem` — `UpdateAfter(FlowField)` — каждой сущности с `Rock` пишет
   `PhysicsVelocity` по направлению из `Flow` к центру следующей клетки; камень
   прекращает движение только когда он не имеет валидного направления в поле.

### Физика

`PhysicsSystemGroup` (Unity Physics) интегрирует скорости косилки и камней, считает
столкновения с препятствиями и между телами (границы поля больше нет — мир бесконечный). Трение камня низкое (0.1),
restitution 0, gravity 0; у косилки масса 1000, чтобы камни не толкали её по полю.

### Presentation

`CameraSystem` — читает `LocalTransform` косилки и пишет перспективную камеру:
`CameraRigState` (`Position = target - forward * CameraDistance`, `Rotation =
RotateX(CameraPitchDegrees)`, `FieldOfView = CameraFieldOfView`, где `target = player +
(0, CameraTargetHeight, 0)`) и `CameraViewState` — четырёхугольник земли, который видит
камера (4 угла экрана, спроецированные лучом на плоскость y = 0; `CameraViewMath.Build`).
`CameraViewState` используют: `AnimationPlayerSystem` (анимация травы только внутри
четырёхугольника с запасом 3 м), `RockLifecycleSystem` (кольцо спавна камней вне
четырёхугольника), в будущем — приоритет загрузки чанков.
`CameraRig.LateUpdate()` применяет состояние к `UnityEngine.Camera` (`orthographic = false`,
позиция, поворот, `fieldOfView`).

## Анимация, скиннинг и шейдер (Latios Kinemation + Mecanim V2)

Подробно — в `Assets/_Project/Docs/LatiosAnimationAndSkinning.md`. Кратко:

* **Bootstrap** (`Assets/_Project/Scripts/LatiosBootstrap/LatiosBootstrap.cs`):
  * `LatiosBakingBootstrap` устанавливает `KinemationBakingBootstrap` и
    `MecanimBakingBootstrap.InstallMecanimAddon`;
  * `LatiosBootstrap` создаёт `LatiosWorld`, встраивает стандартные системы и устанавливает
    `KinemationBootstrap.InstallKinemation` + `MecanimBootstrap.InstallMecanimAddon`;
  * `LatiosEditorBootstrap` создаёт редакторский `LatiosWorld` с Kinemation.
* **Authoring на prefab** (`Game.Authoring`):
  * `Animator` — источник скелета/анимаций для Kinemation;
  * `AnimationClipsAuthoring` — упорядоченный список `AnimationClip`; индекс = `ClipID`,
    `SmartBaker` собирает `SkeletonClipSetBlob` → `AnimationClipsHolder`;
  * `AnimationStateAuthoring` → `AnimationState { CurrentClipID = 0, Time = 0, Speed = 1 }`;
  * `AnimationTransitionAuthoring` → `AnimationTransition { Active = 0, NeedsStart = 0 }`;
  * `SkinnedMeshRenderer` с материалом `Assets/_Project/Art/Shaders/LatiosLit.mat`.
* **Runtime** (`Game.Core`):
  * `AnimationPlayerSystem` (`SimulationSystemGroup`, `UpdateAfter(TransformSystemGroup)`,
    Burst `NonGrassAnimationJob` / `GrassAnimationJob`) сэмплирует текущий клип через
    `OptimizedSkeletonAspect`, `clip.SamplePose`, `skeleton.EndSamplingAndSync()`; при
    активном переходе — `StartNewInertialBlend` / `InertialBlend`, по завершении
    `AnimationState` переключается на целевой клип. Запрос перехода —
    `AnimationUtilities.StartAnimationTransition`.
  * `ExposedSkeletonAnimationSystem` (`SimulationSystemGroup`,
    `UpdateBefore(TransformSystemGroup)`) обслуживает generic-риги (косилка, exposed
    skeleton без `OptimizedSkeletonState`): сэмплирует `SkeletonClipSetBlob` в
    `NativeArray<TransformQvvs>` и пишет позы в `LocalTransform` костей из `BoneReference`
    (кость 0 — корень — пропускается), поддерживает смешивание клипов при переходе.
    Skin­ning Kinemation читает `LocalToWorld` костей, поэтому система идёт до трансформов.
  * `RockLifecycleSystem` (`FixedStep`, до физики) инстанцирует `PrefabSpawner.Prefab` из
    синглтона, добавляет `Rock` и недостающую физику; `PrefabSpawner` запекается из
    `PrefabSpawnerAuthoring` в `Field.unity`.
* **Шейдер** `Lit/LatiosLit` (`Assets/_Project/Art/Shaders/LatiosLit.shadergraph`):
  URP Lit Shader Graph; `Position/Normal/Tangent (Object)` → `Latios Vertex Skinning`
  (`Source = Current`, `Algorithm = Matrix`) → блоки `VertexDescription.Position/Normal/Tangent`.
  Нода генерирует скрытое hybrid-instanced свойство `_latiosCurrentVertexSkinningMatrixBase`,
  подключает `VertexSkinning.hlsl` и вызывает `vertexSkinMatrix` под
  `UNITY_DOTS_INSTANCING_ENABLED`; вне DOTS вершины не деформируются. Материал
  `LatiosLit.mat` включён GPU Instancing; проход `MotionVectors` отключён (используется
  только `Source = Current`). Без Latios-совместимого шейдера Kinemation не сможет
  деформировать меш.

---

## Алгоритм поиска пути (подробно)

### Зачем flow field

Все камни идут к одной цели — косилке. Вместо того чтобы каждый камень искал путь отдельно,
строится одна таблица направлений `Flow` для всей оконной сетки. Пересчёт нужен, когда игрок
переходит в новую клетку или меняется окно/препятствия (`GridVersion`); в среднем это 0–16 раз
в секунду при скорости 8 м/с и клетке 0.5 м.
Все камни просто читают байт из `Flow` по своей клетке — это O(1) на камень за кадр.

### Сетка

* Окно 5×5 чанков по 20 м = 100×100 м, клетка 0.5 м → 200×200 = 40 000 клеток.
  Окно — это ровно набор загруженных чанков вокруг чанка игрока; мир за его пределами
  не существует (для камней это «стена», они туда не доходят, а попавшие — уничтожаются).
* `Origin = WindowMinChunk * ChunkSize`, где `WindowMinChunk = playerChunk - (2, 2)`;
  при смене чанка игрока окно сдвигается и `Origin` меняется.
* Индексация: `index = z * Size.x + x`.
* Мировые координаты клетки: `cell.x = floor((world.x - Origin.x) / CellSize)`,
  `cell.z = floor((world.z - Origin.y) / CellSize)`.
* Центр клетки: `Origin + (cell + 0.5) * CellSize`.
* `Blocked[i]`: 1 — стена/препятствие (расширенное на радиус камня), 0 — проходимо.

### Коды направлений `Flow`

| Код | Смещение клетки | Вектор движения |
|---|---|---|
| 0 | (+1, 0) | +X |
| 1 | (−1, 0) | −X |
| 2 | (0, +1) | +Z |
| 3 | (0, −1) | −Z |
| 4 | (+1, +1) | +X+Z (диагональ) |
| 5 | (+1, −1) | +X−Z (диагональ) |
| 6 | (−1, +1) | −X+Z (диагональ) |
| 7 | (−1, −1) | −X−Z (диагональ) |
| 255 | — | нет направления (стена, клетка игрока, недостижимо) |

### Шаги пересчёта `FlowFieldSystem`

1. **Проверка необходимости.** По позиции игрока вычисляется `playerCell` (clamp в границы
   сетки). Если `FlowValid != 0`, `GridVersion` не изменился и `PlayerCell` совпадает с
   прошлым — выход, ничего не считаем.
2. **Инициализация.** Для всех клеток: `Distance = int.MaxValue`, `Flow = 255`.
   Массивы `m_Distance`/`m_Bucket*` — Persistent NativeArray, переиспользуются между
   перестройками. Головы ведер сбрасываются в `-1` до `m_MaxBucketUsed` (он только растёт
   между перестройками).
3. **Старт.** `Distance[playerCell] = 0`, клетка игрока кладётся в ведро 0 очереди Dial.
   Клетка игрока исследуется даже если её центр попал в blocked (игрок может стоять у края
   расширенной зоны препятствия).
4. **Однопроходный Dijkstra (8 соседей) по ведрам.** Пока очередь не пуста:
   * достаём клетку с минимальной дистанцией;
   * для 4 прямых соседей: `newDist = dist + 10`;
   * для 4 диагональных: `newDist = dist + 14`, причём диагональный шаг разрешён только если
     **обе** ортогональные клетки, прилегающие к общему углу, свободны (запрет срезать угол
     препятствия; клетка игрока считается свободной);
   * если сосед в границах, свободен и `newDist < Distance[сосед]` — обновляем дистанцию,
     сразу пишем `Flow[сосед] = код направления из соседа к текущей клетке` и кладём соседа
     в ведро `newDist`. Второго прохода по сетке нет: направление фиксируется в момент
     релаксации (код берётся из таблицы обратных направлений: из текущей клетки в соседа
     `index+1` → `DirNegX = 1`, `index-1` → `DirPosX = 0`, `index+width` → `DirNegZ = 3`,
     `index-width` → `DirPosZ = 2`; диагонали `index+width+1` → `DirNegXNegZ = 7`,
     `index-width+1` → `DirNegXPosZ = 6`, `index+width-1` → `DirPosXNegZ = 5`,
     `index-width-1` → `DirPosXPosZ = 4`).
   * Внутренние клетки (не на границе сетки) идут по быстрому пути без проверок границ,
     граничные — через `TryRelax`/`TryRelaxDiagonal`; все helper'ы `static unsafe`.
   * Веса 10 и 14 (≈ 10·√2) дают близкий к евклидову оптимальный путь: диагональ не считается
     такой же «дешёвой», как прямой шаг, но там, где она реально короче, алгоритм её выберет.
5. **Фиксация.** `PlayerCell = playerCell`, `FlowValid = 1`. `Flow` у blocked/недостижимых
   клеток остаётся `255`; у клетки игрока — тоже `255`. Инвариант: из любой клетки с
   `Flow != 255` движение по `Direction(code)` приводит к клетке с меньшей дистанцией и в
   итоге к клетке игрока (проверено на Play Mode: 37 131 достижимая клетка, 0 нарушений).

### Очередь с ведрами (Dial's algorithm)

* Вместо бинарной кучи используется массив ведер по дистанции: `m_BucketHead[distance]`
  (голова связного списка), `m_BucketNext[node]`, `m_BucketCell[node]`; веса шагов 10 и 14 —
  целые, поэтому клетки обрабатываются в неубывающем порядке дистанции без логарифма.
* Сложность пересчёта: O(V + E), V = 40 000, E ≈ 8V; на практике очень быстро, Burst.
  Пересчёт дополнительно троттлится (не чаще чем раз в два FixedStep при движении).

### Почему не BFS

Обычный BFS считает каждый шаг за 1, поэтому диагональ была бы «той же длины», что и прямой
шаг, и алгоритм выбирал бы диагонали даже там, где это удлиняет путь или ведёт к углу.
Dijkstra с весами 10/14 даёт действительно кратчайший (в пределах сетки) путь с диагоналями.

## Движение камней (`RockMoveSystem`)

Для каждого камня (Burst `IJobEntity`, выполняется до физики):

1. Иначе вычисляется клетка камня `ToCell(position)`.
2. Читается `code = Flow[cell]`.
   * Если `code != 255`: цель = центр текущей клетки + `Direction(code) * CellSize`, то есть
     центр соседней клетки (для диагонали — диагональной).
   * Если `code == 255` (камень вытолкнуло в blocked/недостижимую клетку, например другим
     камнем): ищется ближайшая свободная клетка с валидным `Flow` в радиусе 4 клеток
     (`TryFindNearestFlowCell`), цель — её центр. Если не найдено — скорость 0.
3. Вектор скорости = нормализованное направление на цель × `Rock.Speed`; угловая скорость 0.
   Скорость перезаписывается каждый FixedStep, поэтому столкновения не «накапливают» срыв
   с маршрута: на следующем шаге камень снова рулит к центру следующей клетки.

## Жизненный цикл камней (`RockContactSystem` / `RockLifecycleSystem`)

* Конфигурация: `PrefabSpawnerAuthoring` в `Field.unity` → baker создаёт синглтон
  `PrefabSpawner { Prefab, Radius, SpawnHeight, MinSpeed, MaxSpeed, Damage,
  MinRespawnDelay, MaxRespawnDelay, MinLifetime, MaxLifetime, MaxAlive }`.
  Если `prefab` не назначен, baker пишет предупреждение и ничего не спавнит.
* `RockContactSystem` — геометрический контакт (OBB косилки vs сфера камня; размеры из
  `MowerSpawner.ColliderSize` и `LocalTransform`): при касании ставит `Rock.HitMower = 1`.
* `RockLifecycleSystem` (managed) — вся жизнь камней:
  * по `Rock.HitMower` камне в зону косилки наносит урон `spawner.Damage` (один раз) и
    исчезает;
  * по истечении `Rock.LifetimeRemaining` камни удаляются;
  * камни в выгруженном чанке (`!grid.IsChunkLoaded(...)`) тоже удаляются — «долг» по камням
    возвращается в очередь таймеров и восполняется постепенно;
  * удалённые камни ставятся в очередь таймеров (`MinRespawnDelay`/`MaxRespawnDelay`) и
    перерождаются в случайную свободную загруженную точку вне экрана вокруг текущей позиции
    игрока (живые + ожидающие ≤ `MaxAlive`);
  * первый спавн через 1.5 с, далее каждые 1.4 с; лимит проверяется через EntityQuery
    на `Rock`.
* Таймер: первый спавн через 1.5 с, далее каждые 1.4 с; пока `RunState.Phase != Playing` —
  ничего не спавнит; лимит `MaxAlive` (по умолчанию 30) проверяется через `EntityQuery`
  на `Rock`.
* Позиция: случайный угол и расстояние от игрока не меньше максимального расстояния до угла
  видимого четырёхугольника земли (`CameraViewState`) + 3 м, чтобы префаб появился за
  пределами экрана. Дополнительно проверяется, что точка вне четырёхугольника камеры
  (`CameraViewMath.Contains(view, p, 1)` = false), внутри окна сетки, клетка не blocked и
  её чанк загружен (`ChunkLoaded`); до 64 попыток. Пока `CameraViewState.Valid == 0`
  (первый кадр) спавн откладывается.
* RNG берётся из `RunState.Rng`, после попыток записывается обратно (детерминизм забега).
* Спавн: `EntityManager.Instantiate` префаба; позиция заменяется на `(x, SpawnHeight, z)`,
  вращение и масштаб префаба сохраняются. Добавляется/обновляется `Rock`; если у префаба
  нет физических компонентов, добавляются `PhysicsVelocity`, `PhysicsWorldIndex(0)`,
  `PhysicsMass` (динамическое тело массой 1, сфера радиуса `Radius`),
  `PhysicsGravityFactor = 0` и `PhysicsCollider` (сфера радиуса `Radius`, трение 0.1,
  restitution 0, `CombinePolicy.Minimum`). Компоненты Kinemation/анимации префаба
  сохраняются.
* Далее `RockMoveSystem` ведёт сущность по flow field, а `AnimationPlayerSystem` каждый
  кадр сэмплирует анимацию на её текущем `LocalToWorld`.

## Состояние игры и кор-луп

Фазы: `Menu`, `Playing`, `GameOver`.

* `RunState` (синглтон) — текущая фаза, `RunTime`, `Generation`, RNG.
* `GameFlowSystem` (`Game.Core`, Initialization, `UpdateBefore(MowerSpawn)`) — владелец
  фаз/команд:
  * команды `StartRun`, `RestartRun`, `ReturnToMenu` (вызываются из UI через
    `GameFlowActions`);
  * при смерти косилки (`MowerDead` включён или `MowerHealth.Current <= 0`) фаза →
    `GameOver`;
  * автоперезапуск по `GameFlowSettings.AutoRestartDelay` (по умолчанию 1.5 с; 0 = ждать
    UI-кнопки).
* Сброс забега in-place: уничтожаются корни с `RunScoped` (косилка, камни, препятствия,
  травинки), инкремент `RunState.Generation`, новый seed берётся из `UnityEngine.Random`;
  препятствия и прочие run-сущности перегенерируются.
* UI-фасад: `GameFlowActions` (`Game.UI`) с методами `StartRun`, `RestartRun`,
  `ReturnToMenu`. Биндинг: `Button.OnClick → GameFlowActions.StartRun` (пример). Компонент
  опционален, добавляется пользователем на любой UI-объект.
* Авторинг `GameFlowAuthoring` (`Game.Authoring`) — опционален; бакеры создают синглтон
  `GameFlowSettings { AutoRestartDelay, StartInMenu }`. Без него `CoreInitSystem` создаёт
  значения по умолчанию (AutoRestartDelay = 1.5, StartInMenu = 0).

## Трава: спавн, состояния и срез

Подробности и инструкция по настройке сцены — `Assets/_Project/Docs/GrassSystem.md`. Кратко:

* **Спавн** (`ChunkStreamSystem`, FixedStep первым): трава принадлежит чанкам, но существует
  только у чанков в видимой трапеции камеры (`CameraViewState` + запас 3 м на активацию и
  12 м на деактивацию). Ушедшие из вида чанки постепенно выгружают траву (бюджет
  `UnloadEntitiesPerStep`). У активного чанка цель `ChunkStreamingSettings.GrassPerChunk`
  (по умолчанию 4000); кадровый бюджет `GrassSpawner.SpawnPerStep` распределяется по
  наименьшему отношению `Spawned/Target`, чтобы все видимые чанки заполнялись равномерно;
  общий потолок `min(MaxAlive, MaxGrassCount=100000)`. Позиции — детерминированный RNG чанка
  (`hash(RunState.Seed, coord, соль)`), вне blocked-клеток и не ближе 1 м к косилке. При
  деактивации/выгрузке RNG чанка сбрасывается, поэтому при возврате трава отрастает заново
  (бесконечный запас). Префаб травы один раз подготавливается: убирается editor-only `EditorRenderData`
  (иначе Game-камера не рисует инстансы), добавляются `Grass` и enableable-состояния
  `GrassIdle`/`GrassFlee`/`GrassDead`, включается `GrassIdle`, выставляется стартовый клип покоя.
* **Состояния** — три enableable-компонента на каждой травинке, ровно один включён; на каждое
  состояние своя система, её запрос матчит только сущности с включённым компонентом:
  * `GrassIdleSystem` — если косилка ближе `FleeRadius`, выключает `GrassIdle`, включает
    `GrassFlee` и просит анимационный переход на `FleeClipID`;
  * `GrassFleeSystem` — двигает травинку от косилки и поворачивает её «лицом» от косилки
    (`LookRotationSafe` по направлению убегания), обходя blocked-клетки (скольжение по грани,
    затем тангенциальное направление); при удалении дальше `FleeRadius + FleeExitMargin`
    возвращает `GrassIdle` и просит переход на `IdleClipID`;
  * `GrassDeadSystem` — считает мёртвых травинок, добавляет `TotalCut` и
    `PendingExperience` в `GrassCutStats`, затем `DestroyEntity` (исчезают в том же кадре).
* **Срез** (`GrassCutSystem`, перед состоянием): использует синглтон `GrassBladeZone`,
  запечённый из `GrassBladeZoneAuthoring` (Holder: пользователь создаёт объект с
  Sphere/Box/CapsuleCollider, коллайдер выключен и служит только шаблоном формы). Зона следует
  за косилкой; `GrassBladeZone.Size` — множитель размера для будущих улучшений лопастей.
  Травинки внутри зоны переводятся в `GrassDead`.
* **Анимация**: ID клипов покоя/побега и длительность перехода задаются в
  `GrassSpawnerAuthoring` (`idleClipId`, `fleeClipId`, `transitionDuration`) и передаются через
  `AnimationUtilities.StartAnimationTransition`; если у префаба нет анимационных компонентов,
  переходы просто пропускаются.
* Все системы состояний и среза — Burst, но планируются однопоточно (`Schedule`), т.к. пишут
  биты enableable-компонентов внутри чанков.

## Ввод и управление

* `InputGatherSystem` (managed, FixedStep до `MowerIdleSystem`) читает клавиши и пишет
  `PlayerIntent`; вне фазы `Playing` обнуляет ввод.
* Движением косилки управляет машина состояний (`MowerIdleSystem`/`MowerMoveSystem`/
  `MowerDamagedSystem`/`MowerDeadSystem`): поворот на 8 направлений, скорость из
  `MowerStats.MoveSpeed` (в `Move`), половина скорости в `Damaged`, ноль в `Idle`/`Dead`;
  инерции нет. Точка спавна и префаб — из `MowerSpawnerAuthoring` в `Field.unity`.

## Камера

* Камера перспективная и смотрит строго на косилку: цель = корень косилки + `CameraTargetHeight`
  (0.6 м), позиция = цель − `forward * CameraDistance`, поворот = `RotateX(CameraPitchDegrees)`
  (без рыскания), вертикальный FOV = `CameraFieldOfView`. Параметры — константы `FieldSettings`.
* `CameraSystem` (ECS, Presentation) каждый кадр пишет `CameraRigState` (позиция/поворот/FOV) и
  `CameraViewState` (видимый четырёхугольник земли через `CameraViewMath.Build`).
* `CameraRig` (MonoBehaviour, `LateUpdate`) включает `orthographic = false` и применяет
  состояние к `Camera.main`; так как камера — обычный Unity-объект, она не может быть чисто
  ECS-сущностью без моста.
* Всё, что раньше считалось от ортографического прямоугольника (`CameraZoom`), переведено на
  `CameraViewState` / `CameraViewMath.Contains`.
