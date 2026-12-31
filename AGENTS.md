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
  * `InitializationSystemGroup` — однократная инициализация и генерация поля;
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
  * `Game.Core` — компоненты + системы, включая `AnimationPlayerSystem` и
    `RockLifecycleSystem` (заменяет `PrefabSpawnSystem`);
  * `Game.Presentation` — `CameraRig`;
  * `Game.Authoring` — авторские MonoBehaviour и baker'ы анимации (`AnimationClipsAuthoring`,
    `AnimationStateAuthoring`, `AnimationTransitionAuthoring`), спавна (`PrefabSpawnerAuthoring`,
    `GrassSpawnerAuthoring`), зоны среза травы (`GrassBladeZoneAuthoring`) и опциональный
    `GameFlowAuthoring`;
  * `LatiosBootstrap` — `ICustomBootstrap` / `ICustomBakingBootstrap` / `ICustomEditorBootstrap`
    для Kinemation + Mecanim V2;
  * `Game.UI` — `GameFlowActions` (фасад кнопок над `GameFlowSystem`).

## Сцены и запуск

* `Assets/_Project/Scenes/Main.unity` — основная сцена: камера (`Main Camera` с
  `CameraRig`), свет, ссылка на SubScene `Field.unity`.
* `Assets/_Project/Scenes/SubScenes/Field.unity` — плоскость земли (10×10, масштаб 8 → 80×80 м),
  `PhysicsStep`, объект с `PrefabSpawnerAuthoring` (камни), объект с `GrassSpawnerAuthoring`
  (трава) и объект с `MowerSpawnerAuthoring` (префаб косилки; пользователь добавляет его сам —
  см. `Assets/_Project/Docs/MowerSystem.md`). Зона среза травы вынесена в префаб косилки
  (`GrassBladeZoneAuthoring` на дочернем объекте с выключенным коллайдером).
* При входе в Play Mode `LatiosBootstrap` создаёт default world и поднимает системы
  Kinemation/Mecanim, а Unity Entities — все системы из `Game.Core`. `CameraRig.Start()`
  находит `Camera.main`, делает её ортографической, наклоняет вниз на
  `CameraPitchDegrees` (`Euler(55, 0, 0)`, не строго вниз), задаёт фон и кэширует query
  на `CameraRigState`.
* Первый кадр: `InitializationSystemGroup` последовательно выполняет
  `CoreInit → GameFlow → MowerSpawn → ObstacleSpawn → ObstacleGridBuild`.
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
| `HalfExtent` | 40 | поле `[-40, +40]` по X и Z (80×80 м) |
| `GroundScale` | 8 | масштаб plane 10×10 в `Field.unity` |
| `CellSize` | 0.5 | размер клетки сетки поиска пути |
| `RockRadius` | 0.5 | радиус камня-заглушки |
| `CameraZoom` | 12 | ортографический half-size камеры |
| `CameraHeight` | 20 | высота камеры над полем |
| `CameraPitchDegrees` | 55 | наклон камеры вниз (90 = строго сверху) |

## Компоненты

| Компонент | Где | Назначение |
|---|---|---|
| `RunState` | синглтон | фаза забега (`Menu`/`Playing`/`GameOver`), время, `Generation`, RNG |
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
| `GridObstacle` | препятствие | half-extent куба для сетки |
| `ObstacleGridData` | синглтон | сетка `Blocked`, направления `Flow`, текущая клетка игрока |
| `CameraRigState` | синглтон | позиция/зум камеры для `CameraRig` |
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
Initialization:  CoreInit → GameFlow → MowerSpawn → ObstacleSpawn → ObstacleGridBuild
FixedStep:       InputGather → RockContact → RockLifecycle → MowerDamage → MowerIdle
                 → MowerMove → MowerDamaged → MowerDead → MowerStateFeedback → FlowField
                 → RockMove → GrassSpawn → GrassCut → GrassIdle → GrassFlee → GrassDead
                 → Physics
Simulation:      TransformSystemGroup → AnimationPlayer → ...
Presentation:    CameraSystem → CameraRig (LateUpdate)
```

### Initialization

1. `CoreInitSystem` (`OrderFirst`) — создаёт синглтоны `RunState` (фаза из
   `GameFlowSettings.StartInMenu`, seed берётся из `UnityEngine.Random`, чтобы каждый забег
   имел свою раскладку), `PlayerIntent`, `CameraRigState`.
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
3. `ObstacleSpawnSystem` — `UpdateAfter(MowerSpawn)` — расставляет 28 статических кубов-препятствий:
   * размер случайный 1.5–2.6 м, цвет коричневый, без теней;
   * между поверхностями препятствий зазор ≥ 2 м, вокруг спавна игрока свободная зона ≥ 10 м;
   * `LocalTransform.Scale = size`, а `BoxGeometry.Size = (1,1,1)` — Unity Physics умножает
     геометрию на масштаб трансформа, поэтому физический бокс совпадает с визуальным и с
     `GridObstacle.HalfExtent = size / 2` (если задать size и там и там, коллайдер станет `size²`);
   * `GridObstacle` хранит half-extent для построения сетки.
4. `ObstacleGridBuildSystem` — `UpdateAfter(ObstacleSpawn)` — строит сетку поиска пути 160×160
   (`CellSize = 0.5`, `Origin = (-40, -40)`) и создаёт синглтон `ObstacleGridData`:
   * клетки границы поля (`x == 0`, `x == 159`, `z == 0`, `z == 159`) — blocked;
   * клетка blocked, если её центр попадает в AABB препятствия, расширенный на `RockRadius`
     (0.5 м): `|cellCenter.x - obstacle.x| <= half + RockRadius` и то же по Z.
   * `Flow` изначально заполнен `255` (нет направления), `FlowValid = 0`.

### FixedStep (до `PhysicsSystemGroup`)

1. `InputGatherSystem` — читает WASD/стрелки (Input System, fallback — legacy Input Manager),
   нормализует вектор (диагональ = полная скорость) и пишет `PlayerIntent.Move`; вне фазы
   `Playing` обнуляет ввод.
1.5. `RockContactSystem` — геометрический контакт (OBB косилки vs сфера камня, размеры из
   `MowerSpawner.ColliderSize` и `LocalTransform`): при касании ставит `Rock.HitMower = 1`.
1.75. `RockLifecycleSystem` (managed) — вся жизнь камней: по `Rock.HitMower` и
   `Rock.LifetimeRemaining` камни с контактом с косилкой получают урон (`spawner.Damage`)
   и уничтожаются; камни по истечении жизни удаляются; удалённые камни ставятся в очередь
   таймеров (`MinRespawnDelay`/`MaxRespawnDelay`) и перерождаются в случайную свободную
   точку вне экрана вокруг текущей позиции игрока; плюс первичный спавн и лимит `MaxAlive`
   (живые + ожидающие ≤ `MaxAlive`).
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
3. `FlowFieldSystem` — общий flow field (Dijkstra, 8 соседей) от клетки игрока.
   Пересчитывается **только** при смене клетки игрока.
4. `RockMoveSystem` — `UpdateAfter(FlowField)` — каждой сущности с `Rock` пишет
   `PhysicsVelocity` по направлению из `Flow` к центру следующей клетки; камень
   прекращает движение только когда он не имеет валидного направления в поле.

### Физика

`PhysicsSystemGroup` (Unity Physics) интегрирует скорости косилки и камней, считает
столкновения с препятствиями, границей поля и между телами. Трение камня низкое (0.1),
restitution 0, gravity 0; у косилки масса 1000, чтобы камни не толкали её по полю.

### Presentation

`CameraSystem` — читает `LocalTransform` косилки и пишет `CameraRigState`
(`Position = (player.x, CameraHeight, player.z - CameraHeight / tan(CameraPitchDegrees))`,
`Zoom = CameraZoom`) — камера отодвинута назад по −Z, чтобы наклонённая ось взгляда
проходила через косилку.
`CameraRig.LateUpdate()` применяет состояние к `UnityEngine.Camera` (позиция, orthographicSize,
поворот `Euler(CameraPitchDegrees, 0, 0)`).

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
строится одна таблица направлений `Flow` для всей сетки. Пересчёт нужен только когда игрок
переходит в новую клетку; в среднем это 0–16 раз в секунду при скорости 8 м/с и клетке 0.5 м.
Все камни просто читают байт из `Flow` по своей клетке — это O(1) на камень за кадр.

### Сетка

* Размер поля 80×80 м, клетка 0.5 м → 160×160 = 25 600 клеток.
* `Origin = (-40, -40)` — мировые XZ координаты угла клетки `(0,0)`.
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
   сетки). Если `FlowValid != 0` и `PlayerCell` совпадает с прошлым — выход, ничего не считаем.
2. **Инициализация.** Для всех клеток: `Distance = int.MaxValue`, `Flow = 255`,
   `HeapPos = -1`. Освобождённые ранее массивы переиспользуются (Persistent NativeArray).
3. **Старт.** `Distance[playerCell] = 0`, клетка игрока кладётся в бинарную min-heap.
   Клетка игрока исследуется даже если её центр попал в blocked (игрок может стоять у края
   расширенной зоны препятствия).
4. **Dijkstra (8 соседей).** Пока куча не пуста:
   * достаём клетку с минимальной дистанцией;
   * для 4 прямых соседей: `newDist = dist + 10`;
   * для 4 диагональных: `newDist = dist + 14`, причём диагональный шаг разрешён только если
     **обе** ортогональные клетки, прилегающие к общему углу, свободны (запрет срезать угол
     препятствия);
   * если сосед в границах, свободен и `newDist < Distance[сосед]` — обновляем дистанцию и
     кладём/уменьшаем ключ в куче.
   * Веса 10 и 14 (≈ 10·√2) дают близкий к евклидову оптимальный путь: диагональ не считается
     такой же «дешёвой», как прямой шаг, но там, где она реально короче, алгоритм её выберет.
5. **Выбор направления (второй проход по сетке).** Для каждой свободной клетки, кроме клетки
   игрока и недостижимых (`Distance == int.MaxValue`):
   * перебираем 8 соседей-кандидатов (для диагоналей — та же проверка углов);
   * для каждого считаем `total = Distance[сосед] + стоимость шага (10 или 14)`;
   * выбираем соседа с минимальным `total`; если `total == Distance[клетки]`, записываем его
     код направления в `Flow[клетка]`.
   * Таким образом `Flow` указывает на соседа, через которого проходит кратчайший путь к игроку.
6. **Фиксация.** `PlayerCell = playerCell`, `FlowValid = 1`.

### Бинарная куча с индексами

* `m_Heap` — массив индексов клеток, `m_HeapPos[cell]` — позиция клетки в куче (`-1` — не в куче).
* `HeapPush`: если клетки нет в куче — добавляет в конец, затем «всплывает» вверх, пока
  дистанция родителя больше; если клетка уже в куче — просто «всплывает» (decrease-key).
* `HeapPop`: достаёт корень (минимум), ставит на его место последний элемент и «просеивает»
  вниз по меньшему из двух детей.
* Сложность пересчёта: O(V log V + E), V = 25 600, E ≈ 8V; на практике очень быстро, Burst.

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
  * удалённые камни ставятся в очередь таймеров (`MinRespawnDelay`/`MaxRespawnDelay`) и
    перерождаются в случайную свободную точку вне экрана вокруг текущей позиции игрока
    (живые + ожидающие ≤ `MaxAlive`);
  * первый спавн через 1.5 с, далее каждые 1.4 с; лимит проверяется через EntityQuery
    на `Rock`.
* Таймер: первый спавн через 1.5 с, далее каждые 1.4 с; пока `RunState.Phase != Playing` —
  ничего не спавнит; лимит `MaxAlive` (по умолчанию 30) проверяется через `EntityQuery`
  на `Rock`.
* Позиция: случайный угол и расстояние от игрока не меньше диагонали прямоугольника камеры
  (`sqrt(halfWidth² + halfHeight²) + 3`), чтобы префаб появился за пределами экрана.
  Дополнительно проверяется, что точка вне прямоугольника камеры и внутри поля с отступом 3 м.
* Кандидат привязывается к центру клетки (`SnapToCellCenter`) и отбрасывается, если клетка
  blocked или за границей поля; до 64 попыток.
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

* **Спавн** (`GrassSpawnSystem`, FixedStep после `RockLifecycleSystem`): батчами по `SpawnPerStep` до
  `min(MaxAlive, FieldSettings.MaxGrassCount=100000)` в случайных точках поля вне blocked-клеток
  и не ближе 1 м к косилке; RNG из `RunState`. Один раз подготавливает runtime-префаб: убирает
  editor-only `EditorRenderData` (иначе Game-камера не рисует инстансы), добавляет `Grass` и
  enableable-состояния `GrassIdle`/`GrassFlee`/`GrassDead`, включает `GrassIdle`, выставляет
  стартовый клип покоя.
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

* `CameraSystem` (ECS, Presentation) каждый кадр копирует XZ позиции косилки в `CameraRigState`
  (со сдвигом назад по −Z под наклон) и ставит `CameraHeight`/`CameraZoom`.
* `CameraRig` (MonoBehaviour, `LateUpdate`) применяет состояние к `Camera.main`; так как
  камера — обычный Unity-объект, она не может быть чисто ECS-сущностью без моста.
