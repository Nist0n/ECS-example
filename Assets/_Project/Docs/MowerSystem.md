# Косилка: спавн из префаба и машина состояний

## Что нужно настроить в сцене

1. В `Assets/_Project/Scenes/SubScenes/Field.unity` создайте объект (например `MoverSpawner`) и
   добавьте на него компонент **`MowerSpawnerAuthoring`**.
2. В поле **`prefab`** перетащите префаб косилки (`Assets/Prefabs/Grasscutter.prefab`).
3. При необходимости настройте остальные поля:
   * `spawnPosition`, `spawnYawDegrees` — где и с каким поворотом (yaw) появляется косилка;
     `spawnPosition.y` — уровень земли под пивотом модели (0 достаточно, коллайдер сдвинут
     вверх на половину высоты сам);
   * `moveSpeed`, `dashCooldown`, `dashSpeed`, `dashTime` — копируются в `MowerStats`;
   * `maxHealth`, `damageSlowMultiplier` (0.5 = −50% скорости), `damageSlowDuration` (1 сек);
   * `idleClipId` (0), `moveClipId` (1), `transitionDuration` — индексы клипов в
     `AnimationClipsAuthoring` префаба и длительность перехода;
   * `visualScale` — общий равномерный масштаб корня косилки (визуал + зона среза). Корень
     сцены масштабируется целиком, поэтому модель сохраняет свои пропорции. Подберите
     значение в инспекторе так, чтобы визуал примерно соответствовал физическому боксу
     `colliderSize` (ориентир для текущего `Grasscutter.prefab`: около `0.1–0.4`; слишком
     маленькое значение, например `0.001`, делает косилку невидимой);
   * `visualRotationOffsetEuler` — доворот корня, если «перед» модели не +Z. Для этой модели
     перед вдоль −X, поэтому по умолчанию `(0, 90, 0)`;
   * `colliderSize` — размер динамического BoxCollider в мировых метрах (1,1,1). Коллайдер
     ставится на корень и приподнят на половину высоты, чтобы не пересекаться с Ground.
4. Без `MowerSpawnerAuthoring` в мире не будет синглтона `MowerSpawner`, косилка не
   заспавнится, в консоли появится предупреждение.

### Важно: материал на скиннинговом меше (ошибка Kinemation)

Модель `2IGP22_D_DeLogi_Gust_Kart.fbx` — **скиннинговая**: у неё есть иерархия костей
`r_kart/b_root/...` и два клипа (`r_kart|`, `r_kart|riding`), которые анимируют кости.
В `Grasscutter.prefab` скелет уже есть (у `SkinnedMeshRenderer` объекта `Kart` заполнены
`m_Bones` — 8 костей — и `m_Avatar` из FBX), поэтому пересобирать префаб из FBX не нужно.
Причина ошибки

```
Kinemation failed to bake a mesh deform data blob for Kart. No deform features were enabled.
```

— материал на `SkinnedMeshRenderer` объекта `Kart`. Kinemation включает деформации только
для материалов, у которых есть Latios-свойства скиннинга (`_latiosCurrentVertexSkinningMatrixBase`
и т.п.). Сейчас это `Assets/_Project/Art/Shaders/LatiosLit.mat` и
`Assets/_Project/Art/Shaders/LatiosGrassCutter.mat` (оба на шейдере `Lit/LatiosLit`,
`LatiosLit.shadergraph`; у второго настроены текстуры/цвет). Обычные URP Lit-материалы
(`Grasscutter.mat` и т.п.) этих свойств не имеют.

Как исправить (в редакторе, кодом префабы не меняются):
* откройте `Grasscutter.prefab`, выберите объект `Kart` (SkinnedMeshRenderer) и назначьте
  ему `LatiosLit.mat` (guid `320a78d6347b76c449aa7a6b24c955b8`) или
  `LatiosGrassCutter.mat` — оба поддерживают скиннинг Kinemation;
* если нужны другие текстуры/цвет — используйте `LatiosGrassCutter.mat` или продублируйте
  `LatiosLit.mat` и меняйте параметры на основе шейдера `Lit/LatiosLit`, а не подменяйте шейдер;
* `GrassBladeZone` (выключенный `BoxCollider`, size `0.59, 0.31, 1.51`, и
  `GrassBladeZoneAuthoring`) остаётся дочерним объектом префаба.

### Зона среза на префабе

На дочернем объекте `GrassBladeZone` уже есть `GrassBladeZoneAuthoring` и выключенный
`BoxCollider`. Авторинг запекает зону на сущность этого дочернего объекта с позой относительно
корня префаба; `MowerSpawnSystem` один раз переносит компонент `GrassBladeZone` на корень
префаба при спавне. Дальше `GrassCutSystem` читает зону с сущности игрока — зона автоматически
следует за косилкой, её поворотом и масштабом. `GrassBladeZone.Size` — множитель размера для
будущих улучшений лопастей.

## Состояния косилки

Четыре enableable-компонента на сущности косилки, включён ровно один:

| Состояние | Система (FixedStep) | Поведение |
|---|---|---|
| `MowerIdle` | `MowerIdleSystem` | скорость 0; при вводе → `MowerMove`; клип `idleClipId` |
| `MowerMove` | `MowerMoveSystem` | поворот на 8 направлений, скорость `MowerStats.MoveSpeed`, клип `moveClipId`; без ввода → `MowerIdle` |
| `MowerDamaged` | `MowerDamagedSystem` | скорость × `damageSlowMultiplier` (50%), длительность `damageSlowDuration` (1 с), клип `moveClipId`; по истечении → `MowerMove` (если есть ввод) или `MowerIdle`; повторный урон обновляет таймер и точку входа |
| `MowerDead` | `MowerDeadSystem` | скорость 0, ввод игнорируется; конец игры (`RunState.Phase = GameOver`) обрабатывается `GameFlowSystem` |

Порядок в `FixedStepSimulationSystemGroup` до физики:
`InputGather → RockContact → RockLifecycle → MowerDamage → MowerIdle → MowerMove → MowerDamaged → MowerDead → MowerStateFeedback → FlowField → RockMove → GrassSpawn → ... → Physics`.

## Урон и здоровье

* `MowerHealth { Current, Max }` — здоровье, инициализируется из `MowerSpawnerAuthoring.maxHealth`.
* Чтобы нанести урон, добавьте элемент в буфер `MowerDamageRequest` на сущности косилки:
  ```csharp
  MowerDamageSystem.RequestDamage(entityManager, mowerEntity, 10f);
  ```
* `MowerDamageSystem` (Burst-джоба) в начале FixedStep списывает здоровье и выставляет
  `MowerStateRequests.Damage` (или `.Death` при здоровье ≤ 0); активная система состояния
  обрабатывает переход.
* Пока здоровье > 0, урон переводит в `MowerDamaged`; при 0 — в `MowerDead`.

## Точки входа состояний (звуки, эффекты, другие действия)

Каждая система состояния при входе (флаг `MowerStateData.JustEntered`) просит анимационный клип
и добавляет `MowerStateEvent { State }` в буфер на косилке. Управляемая система
`MowerStateFeedbackSystem` читает буфер и вызывает `OnMowerStateEntered(MowerState)` — в
`switch` по состояниям (`Idle`, `Move`, `Damaged`, `Dead`) добавляйте звуки, VFX и прочие
main-thread действия. Там же сейчас заглушка конца игры для `Dead`.

## Спавн

`MowerSpawnSystem` (Initialization) ждёт `MowerSpawner` из сцены, один раз подготавливает
runtime-префаб (убирает editor-only `EditorRenderData`, лишнюю физику с дочерних объектов и
переносит `GrassBladeZone` на корень), инстанцирует префаб, применяет `visualScale` и
`visualRotationOffsetEuler` и добавляет на корень: `PlayerTag`, `MowerStats`, `DashState`,
`MowerHealth`, `MowerStateRequests`, `MowerStateData`, буферы `MowerDamageRequest` и
`MowerStateEvent`, четыре состояния (включён `MowerIdle`), `AnimationState`/`AnimationTransition`
(стартовый клип покоя) и динамическое тело Unity Physics (коробка `colliderSize` в мировых
метрах, центр приподнят над землёй, масса 1000, гравитация 0). Сам префаб и объекты сцены код
не создаёт и не изменяет.

У префаба `Grasscutter` generic-риг (`Animator` с иерархией трансформов), поэтому Kinemation
запекает его как **exposed skeleton**. Такие скелеты анимирует
`ExposedSkeletonAnimationSystem` (подробности — в `LatiosAnimationAndSkinning.md`), он
сэмплирует клипы в `LocalTransform` костей до `TransformSystemGroup`, так что скиннинг и
анимация работают с материалом `LatiosLit`.

## Оптимизация

* Горячие системы косилки (состояния, урон, анимации) — Burst-джобы на одну сущность; каждая
  система состояния запускается только когда включён её enableable-компонент (фильтрация
  запроса по enabled-состоянию).
* `MowerDamageSystem` полностью Burst, без обращений к `EntityManager` из main thread.
* Основной расход FPS в сцене — не косилка, а 10 000 анимированных скиннинговых травинок
  (`GrassSpawnerAuthoring.maxAlive = 10000`): при отключённых игровых системах и 10k травы
  ~4–6 FPS, при удалении травы — >200 FPS. Для комфортной работы уменьшите `maxAlive` в
  `GrassSpawner` (например, до 1000–2000) и/или используйте нескиннинговый префаб травы.
