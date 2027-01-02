# Анимация, спавн префаба и Latios-скиннинг

Подробное описание того, как в проекте устроены Latios Kinemation / Mecanim V2,
проигрывание анимаций, спавн анимированного префаба по flow field и шейдер для
вершинного скиннинга.

## Общая схема

```
LatiosBootstrap (ICustomBootstrap)
        │
        ▼
LatiosWorld + системы Kinemation / Mecanim V2
        │
        ├── Baking: анимированный prefab
        │       ├── Animator ──────────────────────────────► Kinemation skeleton / skinned mesh
        │       ├── AnimationClipsAuthoring (список клипов) ► AnimationClipsHolder (BlobAsset)
        │       ├── AnimationStateAuthoring ──────────────► AnimationState
        │       └── AnimationTransitionAuthoring ─────────► AnimationTransition
        │
        └── Runtime
                ├── Префаб лежит в Field.unity через PrefabSpawnerAuthoring
                ├── RockLifecycleSystem (FixedStep, до физики) ─► Instantiate + физика + Rock
                ├── RockMoveSystem ───────────────────────────► скорость по Flow
                ├── PhysicsSystemGroup ───────────────────────► движение и столкновения
                ├── AnimationPlayerSystem (Simulation, после TransformSystemGroup)
                │       └── сэмплирует клип / инерционный переход в OptimizedSkeletonAspect
                ├── ExposedSkeletonAnimationSystem (Simulation, до TransformSystemGroup)
                │       └── сэмплирует клип exposed-скелета в LocalTransform костей
                └── Entities Graphics + Lit/LatiosLit ────────► рисует уже скиннинговые вершины
```

## 1. Bootstrap Latios

Файл: `Assets/_Project/Scripts/LatiosBootstrap/LatiosBootstrap.cs`
Сборка: `Assets/_Project/Scripts/LatiosBootstrap/LatiosBootstrap.asmdef`

Используется минимальный вариант `Transforms – Injection Workflow`: Latios не заменяет
систему трансформов, а встраивается в стандартный цикл Unity Entities. В сборке
обязательно определено `LATIOS_TRANSFORMS_UNITY`; без этого сборка не скомпилируется
из-за `#error`.

Три класса с `[Preserve]`:

* **`LatiosBakingBootstrap : ICustomBakingBootstrap`** — включает в baking:
  * `KinemationBakingBootstrap.InstallKinemation(ref context)` — скелеты, скиннинг,
    `SkinnedMeshRenderer` → ECS-компоненты Kinemation;
  * `MecanimBakingBootstrap.InstallMecanimAddon(ref context)` — поддержка Mecanim V2
    при baking анимаций.
* **`LatiosEditorBootstrap : ICustomEditorBootstrap`** — создаёт `LatiosWorld` для
  редакторского мира, добавляет стандартные Unity-системы и устанавливает только
  `KinemationBootstrap.InstallKinemation(world)`.
* **`LatiosBootstrap : ICustomBootstrap`** — создаёт `LatiosWorld`, назначает его
  `World.DefaultGameObjectInjectionWorld`, добавляет стандартные Unity-системы, затем
  устанавливает `KinemationBootstrap.InstallKinemation(world)` и
  `MecanimBootstrap.InstallMecanimAddon(world)`, после чего добавляет пользовательские
  системы и сортирует встроенные группы (`Initialization`, `Simulation`, `Presentation`).

Отдельной сборки `Game.Bootstrap` и собственных кастомных групп систем нет.

## 2. Что вешается на анимированный prefab

Текущий префаб: `Assets/Prefabs/Goofy Running (1).prefab`.
Он назначен в `PrefabSpawnerAuthoring` в сцене `Assets/_Project/Scenes/SubScenes/Field.unity`.
На корне префаба стоят:

| Компонент | Назначение |
|---|---|
| `Animator` | Нужен Kinemation для baking скелета и клипов; контроллер может быть пустым |
| `AnimationClipsAuthoring` | Список `AnimationClip`, которые попадут в `SkeletonClipSetBlob` |
| `AnimationStateAuthoring` | Добавляет стартовое `AnimationState` |
| `AnimationTransitionAuthoring` | Добавляет стартовое `AnimationTransition` |
| `SkinnedMeshRenderer` | Скиннинг-меш; материал — `Assets/_Project/Art/Shaders/LatiosLit.mat` |

Порядок элементов в `AnimationClipsAuthoring.clips` — это и есть ID клипов:
индекс `0` — первый клип в списке, `1` — второй и т. д. ID используется в
`AnimationState.CurrentClipID` и в запросах перехода.

### Baking

* **Kinemation** при baking префаба создаёт скелет и скиннинг-данные:
  `OptimizedSkeletonHierarchyBlobReference`, `OptimizedSkeletonState`,
  `OptimizedBoneTransform`, `OptimizedBoneInertialBlendState`, `DependentSkinnedMesh` и
  рендер-компоненты Entities Graphics.
* **`AnimationClipsBaker` / `AnimationClipsSmartBakeItem`**
  (`Assets/_Project/Scripts/Game.Authoring/Animation/AnimationClipsAuthoring.cs`):
  * проверяет, что список не пуст и в нём нет `null`;
  * для каждого клипа создаёт `SkeletonClipConfig` (клип, настройки сжатия
    `kDefaultSettings`, события из `ExtractKinemationClipEvents`);
  * через `SmartBlobberHandle<SkeletonClipSetBlob>` просит baker собрать общий
    `SkeletonClipSetBlob`;
  * в `PostProcessBlobRequests` добавляет на сущность `AnimationClipsHolder` со ссылкой
    на готовый blob.
* **`AnimationStateBaker`** добавляет `AnimationState { CurrentClipID = 0, Time = 0, Speed = 1 }`.
* **`AnimationTransitionBaker`** добавляет `AnimationTransition { Active = 0, NeedsStart = 0 }`.

Если у префаба нет `AnimationClipsAuthoring`, `AnimationPlayerSystem` не сможет его
анимировать: система и job требуют `AnimationClipsHolder`.

## 3. Runtime-компоненты анимации

Файл: `Assets/_Project/Scripts/Game.Core/Components/Animation/AnimationComponents.cs`

| Компонент | Поля | Смысл |
|---|---|---|
| `AnimationClipsHolder` | `BlobAssetReference<SkeletonClipSetBlob> AnimationsReference` | Набор baked-клипов и события |
| `AnimationState` | `CurrentClipID`, `Time`, `Speed` | Текущий клип, его время и скорость воспроизведения |
| `AnimationTransition` | `TargetClipID`, `TargetTime`, `Duration`, `Elapsed`, `Active`, `NeedsStart` | Состояние инерционного перехода между клипами |

`AnimationTransition.Active` и `NeedsStart` — `byte`, чтобы компонент оставался
blittable для Burst.

`AnimationUtilities.StartAnimationTransition(in TransitionInfo, in AnimationState, ref AnimationTransition)` —
Burst-метод для запроса перехода:

* если перехода нет и целевой клип совпадает с текущим — запрос игнорируется;
* если переход уже идёт в тот же целевой клип — запрос игнорируется;
* иначе выставляются `Active = 1`, `NeedsStart = 1`, `Elapsed = 0` и параметры цели.

Метод можно вызывать каждый кадр — повторные запросы не перезапускают переход.

## 4. Проигрывание анимации

### Optimized-скелеты (трава, камни): `AnimationPlayerSystem`

Файл: `Assets/_Project/Scripts/Game.Core/System/Animation/AnimationPlayerSystem.cs`

`AnimationPlayerSystem`:

* группа `SimulationSystemGroup`, порядок — `[UpdateAfter(typeof(TransformSystemGroup))]`,
  чтобы к моменту сэмплирования `LocalToWorld` уже был актуален для новых и
  перемещённых сущностей;
* `RequireForUpdate<AnimationClipsHolder>()`;
* каждый кадр запускает Burst `IJobEntity` `NonGrassAnimationJob` с `DeltaTime` и
  передаёт зависимость дальше через `state.Dependency`; `GrassAnimationJob` обслуживает
  траву (сэмплируется раз в 4 кадра, `GrassAnimationStride = 4` — 15 Гц при 60 Гц FixedStep,
  и только для травинок внутри XZ-проекции камеры).

`NonGrassAnimationJob` для каждой подходящей сущности собирает `OptimizedSkeletonAspect`
из `LocalToWorld`, `OptimizedSkeletonHierarchyBlobReference`, `OptimizedSkeletonState`,
буферов `OptimizedBoneTransform`, `OptimizedBoneInertialBlendState`,
`DependentSkinnedMesh`.

### Exposed-скелеты (generic-риг, косилка): `ExposedSkeletonAnimationSystem`

Файл: `Assets/_Project/Scripts/Game.Core/System/Animation/ExposedSkeletonAnimationSystem.cs`

Если у `Animator` префаба `hasTransformHierarchy = true` (generic-риг, как у
`Grasscutter`), Kinemation запекает **exposed skeleton** вместо optimized:

* на корне скелета есть буфер `BoneReference` (сущности костей в порядке breadth-first,
  дочерние `SkinnedMeshRenderer`/`Animator` исключены), `BoneIndex` и
  `SkeletonRootTag`/`DependentSkinnedMesh`, но **нет** `OptimizedSkeletonState`,
  `OptimizedBoneTransform` и т.п.;
* кости — обычные дочерние сущности с `LocalTransform`, которым соответствуют индексы
  `BoneIndex` (порядок совпадает с порядком костей в `SkeletonClipSetBlob`).

`AnimationPlayerSystem` работает только с optimized-скелетами, поэтому для exposed
добавлена отдельная система:

* группа `SimulationSystemGroup`, `[UpdateBefore(typeof(TransformSystemGroup))]` —
  skinning exposed-скелета читает `LocalToWorld` костей (в режиме
  `LATIOS_TRANSFORMS_UNITY` это результат `TransformSystemGroup`), поэтому позу костей
  нужно записать в `LocalTransform` до обновления трансформов;
* Burst `IJobEntity` `ExposedSkeletonAnimationJob` с `[WithNone(typeof(OptimizedSkeletonState))]`
  обрабатывает сущности с `AnimationClipsHolder`, `AnimationState`,
  `AnimationTransition` и `BoneReference`;
* вне перехода время `AnimationState.Time` увеличивается на `DeltaTime * Speed`, клип
  сэмплируется в `NativeArray<TransformQvvs>` через
  `clip.SamplePose(ref pose, clip.LoopToClipTime(time))`, после чего `position`/`rotation`/
  `scale` пишутся в `LocalTransform` костей из `BoneReference` (кость 0 — корень скелета —
  пропускается, чтобы сохранить спавн-трансформ/масштаб);
* при активном `AnimationTransition` сэмплируются оба клипа (текущий и целевой), позы
  смешиваются линейно/`slerp` по `Elapsed / Duration`; по завершении `AnimationState`
  переключается на целевой клип, как в optimized-пути.

### Обычный режим (`transition.Active == 0`)

1. `CurrentClipID` зажимается в диапазон клипов.
2. `AnimationState.Time += DeltaTime * Speed`.
3. Время переводится в зацикленное `clip.LoopToClipTime(Time)`.
4. `clip.SamplePose(ref skeleton, clipTime, 1f)`.
5. `skeleton.EndSamplingAndSync()` — позы применяются, после чего Kinemation/Entities
   Graphics передают итоговые матрицы и позы костей в рендер.

### Режим перехода (`transition.Active == 1`)

1. При `NeedsStart == 1` текущий клип сэмплируется в скелет, вызывается
   `skeleton.StartNewInertialBlend(DeltaTime, transition.Duration)`, флаг сбрасывается.
2. Время целевого перехода увеличивается на `DeltaTime * Speed`.
3. Целевой клип сэмплируется в зацикленное время.
4. `Elapsed += DeltaTime`, вызывается `skeleton.InertialBlend(Elapsed)` — инерционное
   смешивание поз.
5. `EndSamplingAndSync()`.
6. Когда `Elapsed >= Duration`, `AnimationState` переключается на целевой клип
   (`CurrentClipID`, `Time`), переход сбрасывается (`Active = 0`, `NeedsStart = 0`).

## 5. Спавн анимированного префаба

### Authoring

`Assets/_Project/Scripts/Game.Authoring/Spawning/PrefabSpawnerAuthoring.cs`
вешается на GameObject в SubScene `Field.unity`. Поля:

| Поле | По умолчанию | Смысл |
|---|---|---|
| `prefab` | — | Анимированный prefab для спавна |
| `radius` | 0.5 | Радиус сферы-коллайдера и сферы для расчёта массы |
| `spawnHeight` | 0 | Высота точки спавна по Y |
| `minSpeed` / `maxSpeed` | 2.6 / 4.2 | Диапазон случайной скорости |
| `maxAlive` | 30 | Максимум одновременно живых сущностей с `Rock` |

Baker превращает ссылку на prefab в `Entity` (`TransformUsageFlags.Dynamic`) и кладёт
синглтон `PrefabSpawner` (`Game.Core.Components.PrefabSpawner`). Если `prefab` не
назначен, baker пишет предупреждение и компонент не создаётся.

### `RockLifecycleSystem`

Файл: `Assets/_Project/Scripts/Game.Core/System/Rocks/RockLifecycleSystem.cs`
Группа `FixedStepSimulationSystemGroup`, `[UpdateBefore(typeof(PhysicsSystemGroup))]`.

Требует синглтоны `RunState`, `PlayerTag`, `ObstacleGridData`, `PrefabSpawner`.
(`RockContactSystem` перед ней требует `RunState`, `Rock`, `PlayerTag`, `MowerSpawner`.)

Алгоритм:

1. `RunState.RunTime += DeltaTime`; вне фазы `Playing` спавн не идёт.
2. Если `Prefab == Entity.Null` или число сущностей с `Rock` уже `>= MaxAlive` — выход.
3. Таймер: первый спавн через `1.5` с, далее интервал `1.4` с.
4. Позиция игрока берётся из `LocalTransform` сущности с `PlayerTag`.
5. Радиус кольца спавна: максимальное расстояние от игрока до угла видимого четырёхугольника
   земли `CameraViewState` (проекция углов экрана перспективной камеры на `y = 0`) плюс
   запас `3` м. Пока `CameraViewState.Valid == 0` (первый кадр), спавн откладывается.
   Дополнительно кандидат проверяется: он вне четырёхугольника камеры (`CameraViewMath.Contains`
   с запасом 1 м), внутри окна сетки 200×200, его клетка не `Blocked` и её чанк загружен
   (`ObstacleGridData.IsChunkLoaded`).
6. RNG берётся из `RunState.Rng`; до 64 попыток:
   * случайный угол и расстояние от игрока `minDistance + [0, 9)`;
   * проверка границ окна и что точка вне экрана;
   * привязка к центру клетки `SnapToCellCenter`;
   * клетка отбрасывается, если `Blocked` или чанк выгружен;
   * при успехе выбирается случайная скорость в `[MinSpeed, MaxSpeed]`.
   Состояние RNG записывается обратно в `RunState` — детерминизм забега сохраняется.
   Камни, попавшие в выгруженный чанк, уничтожаются и встают в общую очередь таймеров
   перерождения (`MinRespawnDelay`..`MaxRespawnDelay`), поэтому дозаполняются постепенно.
7. `EntityManager.Instantiate(prefab)`.
8. Позиция сущности заменяется на `(x, SpawnHeight, z)`; вращение и масштаб префаба
   сохраняются. При наличии `LocalToWorld` он сразу обновляется.
9. Добавляется/обновляется `Rock { Radius, Speed, SpawnPosition }`.
10. Если у префаба не хватает физических компонентов, добавляются:
    * `PhysicsVelocity`;
    * `PhysicsWorldIndex(0)`;
    * `PhysicsMass.CreateDynamic(MassProperties.CreateSphere(Radius), 1)`;
    * `PhysicsGravityFactor { Value = 0 }`;
    * `PhysicsCollider` — сфера радиуса `Radius`, трение `0.1`, restitution `0`,
      `CombinePolicy.Minimum`.

Kinemation-компоненты префаба (скелет, скиннинг, рендер) при этом сохраняются.
Дальше `RockMoveSystem` каждый FixedStep пишет `PhysicsVelocity` по направлению из
`Flow`, а `PhysicsSystemGroup` двигает сущности и считает столкновения. Анимация
при этом не зависит от физики: `AnimationPlayerSystem` просто сэмплирует клип на
текущем `LocalToWorld` сущности.

## 6. Шейдер и материал для Latios Vertex Skinning

Файлы:

* `Assets/_Project/Art/Shaders/LatiosLit.shadergraph` — URP Lit Shader Graph,
  имя шейдера `Lit/LatiosLit`;
* `Assets/_Project/Art/Shaders/LatiosLit.mat` — материал на его основе (включён
  `Enable GPU Instancing`, отключён проход `MotionVectors`).

Граф:

```
Position (Object)      ─┐
Normal Vector (Object) ─┼─► Latios Vertex Skinning ─┬─► VertexDescription.Position
Tangent Vector (Object)┘   Source = Current          ├─► VertexDescription.Normal
                           Algorithm = Matrix        └─► VertexDescription.Tangent
```

* Цель графа — только `UniversalTarget` / `UniversalLitSubTarget`.
* В графе нет HDRP-объектов: при генерации они были удалены, чтобы не тянуть
  лишние зависимости.
* Используется нода `Latios.Kinemation.Editor.ShaderGraphNodes.LatiosVertexSkinningNode`
  с `m_source = 0 (Current)` и `m_algorithm = 0 (Matrix)`.
* Входы ноды — object-space `Position`, `Normal Vector`, `Tangent Vector`.
* Выходы — `Skinned Position`, `Skinned Normal`, `Skinned Tangent` — идут в
  соответствующие блоки `VertexDescription`.

### Что генерирует нода

В сгенерированном шейдере для каждого прохода появляется:

* скрытое свойство `_latiosCurrentVertexSkinningMatrixBase` с
  `HLSLDeclaration.HybridPerInstance`;
* `#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"`
  (даёт `#pragma multi_compile _ DOTS_INSTANCING_ON`);
* под `UNITY_DOTS_INSTANCING_ENABLED`:
  * `#include "Packages/com.latios.latiosframework/Kinemation/ShaderLibrary/VertexSkinning.hlsl"`;
  * `baseIndex = asuint(UNITY_ACCESS_HYBRID_INSTANCED_PROP(_latiosCurrentVertexSkinningMatrixBase, float))`;
  * `vertexSkinMatrix(IN.BoneIndices, IN.BoneWeights, baseIndex, position, normal, tangent, ...)`;
* без `UNITY_DOTS_INSTANCING_ENABLED` вершины возвращаются без изменений (fallback
  для обычного рендера вне DOTS).

### Как это связано с Kinemation

Kinemation при baking/material-валидации ищет в материале свойства вида
`_latiosCurrentVertexSkinningMatrixBase` (и другие варианты для Previous/TwoAgo/DQS/Deform).
Если свойство есть, материал классифицируется как поддерживающий деформацию, и
Entities Graphics получает per-instance смещение к массиву скиннинг-матриц. При
рендере Latios-шейдер читает это смещение из DOTS Instanced Property и берёт нужные
матрицы костей из глобального буфера.

Поэтому:

* для анимированного меша нужен материал с `Lit/LatiosLit` (или другой шейдер с нодой
  `Latios Vertex Skinning`);
* обычный `URP/Lit` не подходит — вершины не будут деформироваться;
* если делать свой Shader Graph, нужно повторить подключение трёх каналов
  (Position/Normal/Tangent) через `Latios Vertex Skinning` и оставить `Source = Current`,
  `Algorithm = Matrix`, как в `LatiosLit`.

### Ограничения текущего шейдера

* `Source = Current` — поддержки предыдущей позы для per-vertex motion vectors нет;
  поэтому в материале отключён проход `MotionVectors`.
* `Algorithm = Matrix` — используется матричный LBS; dual quaternion не выбран.
* Шейдер рассчитан на URP. Для HDRP/Built-in нужен отдельный граф/материал.

## 7. Как менять и расширять

* **Добавить/заменить клип** — отредактировать список `clips` в `AnimationClipsAuthoring`
  на префабе. Порядок списка = ID клипов; после изменения перепечь SubScene.
* **Сменить стартовый клип** — поменять стартовые значения в `AnimationStateBaker`
  (сейчас `CurrentClipID = 0`, `Time = 0`, `Speed = 1`) или выставить компонент
  `AnimationState` в runtime.
* **Плавно переключить клип из кода** — вызвать
  `AnimationUtilities.StartAnimationTransition(new TransitionInfo { TargetClipID = ..., Duration = ... }, state, ref transition)`.
* **Другой префаб** — назначить его в `PrefabSpawnerAuthoring.prefab` в `Field.unity`.
  На префабе должны быть `Animator`, `AnimationClipsAuthoring`, `AnimationStateAuthoring`,
  `AnimationTransitionAuthoring` и `SkinnedMeshRenderer` с Latios-совместимым материалом.
* **Другой цвет/текстуры** — дублировать `LatiosLit.mat` и менять параметры Lit
  (Base Map, Base Color, Normal Map, Metallic/Smoothness и т. д.), не меняя шейдер.
* **Другой материал/шейдер** — использовать `Lit/LatiosLit` как основу; при создании
  нового графа обязательно оставлять ноду `Latios Vertex Skinning` в vertex-части.
