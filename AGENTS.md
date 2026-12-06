# AGENTS.md — Lawnmower Survivors («Газонокосилка: Выживание»)

Общий технический план проекта для чтения человеком и агентом. Источник истины по геймплею — диздок
`Диздок газонокос.txt`; по стеку — `Стек.txt`. Этот файл описывает **целевую архитектуру**; реализация
ведётся по разделам ниже.

**Стек проекта (фактический):**

| Компонент | Версия | Роль |
|---|---|---|
| Unity | 6000.3.25f1 (Unity 6) | редактор/рантайм |
| com.unity.entities | 1.4.8 | ECS ядро (`ISystem`, `IJobEntity`, baking, subscenes) |
| com.unity.entities.graphics | 1.4.21 | рендер сущностей (URP) |
| com.unity.physics | 1.4.7 | коллизии (PhysicsSystemGroup в FixedStep) |
| com.unity.inputsystem | 1.20.0 | ввод → Intent |
| com.unity.render-pipelines.universal | 17.3.0 | рендер-пайплайн |
| UI Toolkit (встроенный) | — | HUD, карточки улучшений, мета-магазин |
| Netcode for Entities | **не установлен** | одиночная игра (см. Открытые вопросы) |

**Текущее состояние:** `Assets/Scripts` содержит учебный ECS-пример (spawner/enemies/stamina) — он **не
является частью целевой архитектуры** и будет вынесен/переписан при реализации. Целевое дерево — раздел 8.

**Именование в Entities 1.4 (важно):** группы называются `FixedStepSimulationSystemGroup` и
`VariableRateSimulationSystemGroup` (термин «VariableStep» из задания устарел). Также доступны
`LateSimulationSystemGroup` и `AfterPhysicsSystemGroup`.

---

## 1. АНАЛИЗ ГДД

### 1.1 Механики → домены

| Механика из ГДД | Домен |
|---|---|
| WASD/стик, рывок | **Input** |
| Движение косилки, разгон, торможение, рывок, столкновения с деревьями | **Movement** |
| Радиус ножей, срез травы/цветов, урон по камням ножами, отбрасывание | **Mowing/Combat** |
| Трава: спавн чанков, паника, steering, срез, регенерация вне видимости | **Field** |
| Камни: состояния, обход деревьев, телеграф, лимит, волны | **AI**, **Spawning** |
| Путь камней (flow field по сетке препятствий), инфляция клеток | **Pathfinding** |
| Столкновения: камень–дерево, камень–косилка, ножи–камень | **Physics/Combat** |
| Опыт, уровни, комбо, очки | **Progression/Economy** |
| Пауза на уровень, выбор 1 из 3, применение улучшений | **Progression**, **GameFlow** |
| Смерть, конвертация очков в мета-валюту | **GameFlow**, **Economy/Meta** |
| Мета-магазин (6 улучшений), сохранение | **Meta** |
| Частицы, пыль, искры, след на газоне, звук | **VFX/Audio** |
| Камера top-down, телеграф камней | **Presentation** |
| HUD, экраны выбора/счёта/магазина | **UI** |

### 1.2 Домены: state / события / запросы-команды

| Домен | State (компоненты) | Events (буферы) | Requests/Commands |
|---|---|---|---|
| Input | `PlayerIntent` (singleton) | — | `UiCommand` (из UI в ECS) |
| Movement | `LocalTransform`, `PhysicsVelocity`, `DashState` | — | чтение `PlayerIntent` |
| Field | `GrassSlot`, `GrassChunkId`, `Panic`, `Mowed`, реестр чанков | `MowedEvent` | load/unload чанка (ECB) |
| Combat/Mowing | `MowerStats`, `Health` (камни) | `DamageEvent`, `RewardEvent` | blade-query по кругу |
| AI/Rocks | `RockState`, `RockKind` | — | activation из пула |
| Pathfinding | `ObstacleGridData` (Blocked, FlowDir) | — | пересчёт по смене клетки игрока |
| Spawning | `RunState` (волна, таймер, RNG), `ViewBounds` | `VfxRequest`, `AudioRequest` | активация камня из пула |
| Progression | `XpState`, `ActiveUpgrade[]`, `MowerStats`, `UpgradeCard[]` | `RewardEvent` | level-up → пауза → выбор |
| Economy | `ScoreState`, `ComboState` | `RewardEvent` | конвертация при конце забега |
| Meta | `MetaState` (валюта, маска покупок) | — | покупка, запись сейва (managed) |
| GameFlow | `RunState.Phase` | — | включение/выключение групп |
| VFX/Audio | пулы сущностей/debris | `VfxRequest`, `AudioRequest` | — |
| UI | мост: HUD-состояние → элементы | — | `UiCommand` |

### 1.3 Горячие и холодные системы

| Класс | Системы | Частота / сущности |
|---|---|---|
| **Горячие** | `GrassPanicMoveSystem`, `MowedVisualSystem`, `MowerBladeSystem`, `GrassPanicTriggerSystem`, `DebrisSystem` | каждый кадр, 10k+ травинок |
| **Горячие (fixed)** | `PlayerControlSystem`, `RockMoveSystem`, `FlowFieldSystem`, `CollisionEventSystem`, `DamageApplySystem`, Unity Physics | 60 Гц, ≤64 тел + физика |
| **Средние** | `GrassChunkStreamingSystem`, `GrassRegistrySystem`, `UiBridgeSystem`, `CameraSystem` | на событие / каждый кадр, дешёвые |
| **Холодные** | `WaveDirectorSystem` (≈1/с), `GameFlowSystem`, `UpgradeChoiceSystem`, `UpgradeApplySystem`, `RunEndSystem`, `StatsRecomputeSystem` | на триггер |
| **Очень холодные** | `TreeScatterSystem` (1 раз), `ObstacleGridBuildSystem` (1 раз), `PoolInitSystem` (1 раз), `MetaLoadSystem`/`MetaSaveSystem` (I/O), `RunSetupSystem` (на забег) | единичные |

Вывод: оптимизировать нужно **траву** (масса) и **контактный цикл** (60 Гц); остальное — дешёвый код
на main thread.

---

## 2. СЛОИ АРХИТЕКТУРЫ

### 2.0 Диаграмма слоёв и правила зависимостей

```
┌─────────────────────────────────────────────────────────────────┐
│ Infrastructure  (Game.Bootstrap)                                │
│  ICustomBootstrap, InputReader, CameraRig, AudioPool, UI doc    │  ← единственный слой,
└───────┬─────────────────┬──────────────────┬────────────────────┘    который знает о всех
        │                 │                  │
        ▼                 ▼                  ▼
┌───────────────┐  ┌──────────────────┐  ┌────────────────────────┐
│ Content       │  │ Simulation       │  │ Presentation / UI      │
│ Authoring     │  │ (Game.Core/      │  │ (Game.Presentation,    │
│ (Game.        │  │  Systems)        │  │  Game.UI)              │
│  Authoring)   │  │                  │  │                        │
│ SO → Baker →  │  │ ISystem/IJobEntity│ │ мосты: камера, аудио,  │
│ Blob/компоненты│ │ + группы/порядок │  │ UI Toolkit, рендер-мост│
└───────┬───────┘  └────────┬─────────┘  └───────────┬────────────┘
        │                   │                        │
        ▼                   ▼                        ▼
┌─────────────────────────────────────────────────────────────────┐
│ Data Layer  (Game.Core/Components)                               │
│  IComponentData / IBufferElementData / Shared / Enableable /     │
│  Cleanup / Tag / BlobAssetReference — чистые структуры, 0 deps   │
└─────────────────────────────────────────────────────────────────┘
```

**Правила зависимостей (жёсткие):**

1. **Data Layer** не ссылается ни на что, кроме `Unity.Entities`/`Unity.Mathematics`/`Unity.Collections`.
2. **Simulation** ссылается только на Data. Запрещено: `UnityEngine` (кроме `Debug`/`ProfilerMarker`),
   ссылки на MonoBehaviour, UI, камеру, аудио.
3. **Presentation/UI** читает Data (и пишет *только* presentation-состояние: `CameraRigState`,
   мостовые синглтоны). Presentation **не пишет** геймплей-компоненты — управление идёт через
   `UiCommand`/`PlayerIntent` (command pattern).
4. **ContentAuthoring** ссылается на Data (+ ScriptableObject-конфиги). Baker'ы не вызывают системы.
5. **Infrastructure** — единственная точка сборки: bootstrap, MonoBehaviour-мосты; ему разрешены все ссылки.
6. Новая механика = Data-компоненты → системы в своей доменной подгруппе → (опц.) baker; **без**
   MonoBehaviour-логики, где это решается чисто на ECS (MonoBehaviour допустим только для движковых
   объектов: камера, AudioSource, ввод, UI Toolkit).

**Assembly Definition'ы** (по слоям, зависимости только «вниз»):

```
Game.Core            → Unity.Entities, Collections, Mathematics, Burst, Physics, Entities.Graphics
Game.Authoring       → Game.Core
Game.Presentation    → Game.Core
Game.UI              → Game.Core (+ UnityEngine.UIElements)
Game.Bootstrap       → Game.Core, Game.Presentation, Game.UI, Game.Authoring
Game.Core.Tests      → Game.Core
```

### 2.1 Data Layer

| Тип | Применение в проекте | Пример |
|---|---|---|
| `IComponentData` | обычный state | `Health`, `RockState` |
| `IEnableableComponent` | частые переключения без structural changes | `Panic`, `Mowed`, `Inactive` |
| `ISharedComponentData` (unmanaged) | фильтрация целого чанка травы одним вызовом | `GrassChunkId` |
| `IComponentData` + `NativeArray` (синглтон) | большие сетки/реестры, владение — система | `ObstacleGridData` |
| `IBufferElementData` | event-очереди, прогресс улучшений | `MowedEvent`, `ActiveUpgrade` |
| `ICleanupComponentData` | отложенная деструкция с 1 кадром гарантии валидности | `PendingDespawn` |
| Tag (`IComponentData` без полей) | маркеры архетипов | `PlayerTag`, `TemplateTag`, `FlowerTag` |
| `BlobAssetReference<T>` в компоненте | неизменяемый конфиг на всех сущностей | `ConfigRefs` |
| `[ChunkSerializable]` | компоненты с native-полями (дебаг/инспекторы) | `ObstacleGridData` |

Правила памяти в Data-слое — раздел 6.

### 2.2 Simulation Layer

* Все системы — `ISystem` + `[BurstCompile]` (managed-исключения: ввод, UI-мост, аудио, файловый I/O —
  явно помечены). `SystemBase` не используется вовсе.
* Группы: встроенные `InitializationSystemGroup`, `SimulationSystemGroup`
  (`FixedStepSimulationSystemGroup` + `VariableRateSimulationSystemGroup` + `LateSimulationSystemGroup`),
  `PresentationSystemGroup`; кастомные: `InputSystemGroup`, `GameplaySystemGroup`, `FlowSystemGroup`,
  `PrePhysicsSystemGroup`. Кастомная группа = `public partial class X : ComponentSystemGroup { }`
  с `[UpdateInGroup(...)]` — создаётся автоматически как система, bootstrap не нужен.
* Порядок внутри группы — только явный: `[UpdateBefore]/[UpdateAfter]`, `OrderFirst/OrderLast`.
  Никогда не полагаться на порядок объявления.
* **Правило кросс-группового порядка:** относительный порядок `FixedStepSimulationSystemGroup` ↔
  `VariableRateSimulationSystemGroup` пакет не гарантирует (обе `OrderFirst`). Проектируем так, чтобы
  жёстких зависимостей «variable → fixed в том же кадре» не было; допустимая цена — задержка событий ≤ 1 кадр.
* Structural changes — **только** через два ECB-синглтона (см. 5.3): спавн/загрузка →
  `BeginSimulationEntityCommandBufferSystem`, деспавн/финализация → `EndSimulationEntityCommandBufferSystem`.
  Не более 2 sync points в кадр.
* Пауза (выбор улучшения / конец забега) = `group.Enabled = false` у подгрупп (см. 5.4), а не `Time.timeScale`.
* Состояние между кадрами — только в компонентах/буферах; статические mutable-поля запрещены
  (сброс через `[RuntimeInitializeOnLoadMethod]` при необходимости).

**Чек-лист добавления механики:** 1) компоненты в `Game.Core/Components/<Domain>/`; 2) система в
доменной подгруппе с явным `[UpdateBefore/After]`; 3) события — буфер на `EventHub` с указанием
потребителя и точки очистки; 4) при необходимости — baker/SO в `Game.Authoring`; 5) тест на чистую
логику (прогресс/буффы) в `Game.Core.Tests`.

### 2.3 Presentation Layer

* **Рендер:** Entities Graphics, URP. Трава/цветы — инстансинг одного меша+материала на архетип
  (максимальный батч). Скрытие/подсказка — через `LocalTransform.Scale` (stubble → 0) и фрустум-куллинг;
  запасной рычаг при необходимости — `Unity.Rendering.DisableRendering` (добавляется/снимается в ECB).
* **Камера:** логика (следование, зум, тряска) — ECS-система `CameraSystem` → singleton `CameraRigState`;
  применение — MonoBehaviour `CameraRig` (камера — движковый объект). Обоснование: чистый ECS не умеет
  управлять `UnityEngine.Camera`; логика при этом остаётся тестируемой и Burst.
* **UI:** UI Toolkit runtime. Односторонний мост: `UiBridgeSystem` (Presentation) поллит
  `XpState/ScoreState/Health/RunState.Phase` → обновляет элементы только при изменении (dirty-check);
  обратно UI пишет `UiCommand` (singleton) → потребляет `FlowSystemGroup`. Обоснование: UI Toolkit не
  имеет доступа к ECS, polling-мост дешевле события-на-каждый-кадр.
* **Аудио:** пул `AudioSource` (MonoBehaviour) + `AudioEventSystem` (managed, ≤20 вызовов/кадр) из
  `AudioRequest`. Обоснование: ECS-аудио в пакетах нет, объём работы микроскопический.
* **VFX:** чистый ECS-debris (квады с lifetime, пул 512) из `VfxRequest` — без `ParticleSystem`,
  чтобы не ломать pooling/GC-требования ГДД. `ParticleSystem`-мост допустим только как арт-замена (см. 9).

### 2.4 ContentAuthoring Layer

* ScriptableObject-конфиги (таблица баланса, волны, пул улучшений) → `Baker` строит **BlobAsset**
  (`BlobBuilder`) → `BlobAssetReference<T>` в singleton-компоненте `ConfigRefs`. Обоснование: конфиг
  неизменяем, читается из Burst-джобов, одна копия на мир.
* Statically-baked контент (земля, игрок, шаблоны сущностей, шаблон дерева) — SubScene + baker-компоненты.
  Деревья расставляются `TreeScatterSystem` при старте поля (решение 9.1.9).
* Runtime-контент (трава, камни, debris) — не бейкится: пулы и стриминг из шаблонов (раздел 7).

### 2.5 Infrastructure (миры, bootstrap, settings, debug)

* **Мир:** один default world (одиночная игра). Netcode-миров нет. Дополнительных world'ов не заводим —
  обоснование: нет серверной логики и нестабильных долгих задач, требующих изоляции.
* **Bootstrap:** `ICustomBootstrap.Initialize` → `DefaultWorldInitialization.Initialize(defaultWorldInjection: true)`
  + установка debug-флагов. Обоснование: явная точка входа вместо магии автосоздания.
* **Runtime-синглтоны** (`RunState`, `EventHub`, `ConfigRefs` — бейкится, `MetaState`, `ViewBounds`,
  `ComboState`) создаются явно в `CoreInitSystem` через `EntityManager`, а не полагаются на автосоздание.
* **Settings:** баланс — в SO (раздел 7); runtime-настройки (логирование, debug-draw) — в
  `GameDebugSettings` singleton.
* **Debug:** Entities Hierarchy, ProfilerMarker в горячих системах, editor-only `DebugDrawSystem`
  (сетка препятствий, стрелки flow field, радиус ножей), `[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]`.

---

## 3. КОМПОНЕНТЫ (Data Model)

Все сигнатуры — целевые. Поля публичные (ECS-конвенция), имена PascalCase.

### 3.1 Core / GameFlow / прогресс

```csharp
public enum RunPhase : byte { Menu, Playing, ChoosingUpgrade, RunEnded }

public struct RunState : IComponentData                  // singleton
{
    public RunPhase Phase;
    public float RunTime;                                // время забега (сек)
    public int WaveIndex;
    public int RocksAlive;
    public int LevelUpPending;                           // сколько уровней ждут выбора
    public Unity.Mathematics.Random Rng;                 // детерминированный RNG забега
}

public struct ComboState : IComponentData                // singleton
{
    public float Multiplier;      // x1.5..x3 по очкам
    public float WindowLeft;      // окно непрерывной косьбы
    public float DamageLockLeft;  // после урона множитель сбрасывается
}

public struct XpState : IComponentData
{
    public int Level;
    public float Current;
    public float ToNext;
}

public struct ScoreState : IComponentData { public int Value; }

public struct Health : IComponentData { public float Value; public float Max; }

public struct PlayerTag : IComponentData { }             // Tag

public struct MetaState : IComponentData                 // singleton
{
    public int Currency;                                 // мета-валюта
    public ushort OwnedMetaUpgrades;                     // битовая маска покупок
}
```

### 3.2 Input / Movement

```csharp
public struct PlayerIntent : IComponentData              // singleton, пишет InputGatherSystem
{
    public float2 Move;                                  // WASD/стик, нормализован
    public byte DashPressed;                             // edge-trigger
}

public struct DashState : IComponentData
{
    public float CooldownLeft;
    public float ActiveLeft;
    public float3 Direction;
}
```

Движение — не отдельный `Velocity`-компонент, а **`Unity.Physics.PhysicsVelocity`**: косилка и камни —
dynamic-тела (gravity 0), управляются заданием скорости; интеграция и экспорт позиции — за физику.
Обоснование: один источник позиции, корректные контакты «тело–дерево» без кастомной коллизии.

### 3.3 Field (трава/цветы)

```csharp
public struct GrassSlot : IComponentData
{
    public int2 Coord;                                   // мировая координата слота решётки
}

public struct GrassChunkId : ISharedComponentData, IEquatable<GrassChunkId>
{
    public int Value;                                    // id чанка; фильтр выгрузки одним вызовом
}

public struct Panic : IEnableableComponent               // включается только в радиусе паники
{
    public float TimeLeft;
    public float3 Velocity;
    public float3 Origin;                                // точка возврата
}

public struct Mowed : IEnableableComponent               // включена = скошена
{
    public float TimeLeft;                               // до полного скрытия (scale → 0)
}

public struct FlowerTag : IComponentData { }             // Tag: другой меш, другой reward
public struct TemplateTag : IComponentData { }           // Tag: скрытый шаблон, WithNone во всех запросах
public struct PendingDespawn : ICleanupComponentData     // отложенная деструкция (1 кадр)
{
    public float Grace;
}
```

Стратегия памяти: позиция травинки **выводится из `GrassSlot.Coord`** (детерминированная решётка с
джиттером-хешем), а не хранится отдельно; маппинг слот → entity — `NativeParallelHashMap` в
`ChunkRegistryData` (см. 6.2). Никаких per-entity конфигов: урон/опыт — из `ScoreTableBlob` по типу.

### 3.4 Rocks / AI / Pathfinding

```csharp
public enum RockStateKind : byte { Spawn, RollToPlayer, Charge, Stunned, Dead }

public struct Rock : IComponentData
{
    public float Radius;
    public float ContactDamage;                          // урон косилке при контакте
}

public struct RockKind : IComponentData
{
    public float RollSpeed;
    public float ChargeSpeed;
    public float ChargeDistance;                         // дистанция переключения на Charge
}

public struct RockState : IComponentData
{
    public RockStateKind Kind;
    public float TimeLeft;                               // таймер Spawn/Stunned
}

public struct Inactive : IEnableableComponent { }        // enabled = в пуле (запрошено WithNone)

public struct TreeObstacle : IComponentData              // создаётся TreeScatterSystem, статика
{
    public float Radius;
}

[ChunkSerializable]
public struct ObstacleGridData : IComponentData         // singleton, владение — ObstacleGridBuildSystem
{
    public int2 OriginCell;
    public int2 Size;                                    // всё поле, 1 клетка = 1 м
    public NativeArray<byte> Blocked;                    // дерево + инфляция под радиус камня
    public NativeArray<byte> FlowDir;                    // скользящее окно 128×128 вокруг игрока, 0..8
    public int2 FlowOriginCell;
    public int2 FlowPlayerCell;                          // клетка, для которой пересчитан flow
}
```

Состояние `Dead` существует в enum, но живёт <1 кадра: смерть сразу переводит камень в `Inactive`
(пул) — структурных изменений нет (см. 6.4).

### 3.5 Прогресс / улучшения

```csharp
[Flags]
public enum UpgradeFlags : ushort
{
    None             = 0,
    MulchingKnives   = 1 << 0,   // Мульчирующие ножи
    ReinforcedDeck   = 1 << 1,   // Усиленная дека
    HydraulicDash    = 1 << 2,   // Гидравлический рывок
    Bumper           = 1 << 3,   // Отбойник
    HeavyRoller      = 1 << 4,   // Тяжёлый каток
    MulchCloud       = 1 << 5,   // Мульча (замедляющее облако)
    CalmGrass        = 1 << 6,   // Спокойная трава
    FlowerParadise   = 1 << 7,   // Цветочный рай
    Collector        = 1 << 8,   // Сборщик
    Economy          = 1 << 9,   // Экономия
}

public struct MowerStats : IComponentData               // производные значения (после StatsRecompute)
{
    public float MoveSpeed;
    public float BladeRadius;
    public float BladeDamage;
    public float ContactDamageTaken;                     // множитель входящего урона
    public float CollectRadius;
    public float ScoreGainMult;
    public float XpGainMult;
    public float PanicRadius;                            // триггер паники (Спокойная трава)
    public float FlowerSpawnChance;
    public float DashCooldown;
    public float DashSpeed;
    public float DashTime;
    public UpgradeFlags Flags;                           // поведенческие переключатели
}

[InternalBufferCapacity(8)]
public struct ActiveUpgrade : IBufferElementData          // буфер на игроке: что взято и на каком уровне
{
    public ushort Id;
    public byte Level;
}

[InternalBufferCapacity(3)]
public struct UpgradeCard : IBufferElementData            // singleton-буфер: 3 карточки на выбор
{
    public ushort Id;
    public byte Rarity;
    public byte CurrentLevel;
}

public struct UiCommand : IComponentData                  // singleton, пишет UI, потребляет FlowSystemGroup
{
    public UiCommandKind Kind;                            // SelectCard / BuyMeta / Continue / Restart
    public byte Index;
}
```

`MowerStats` — **derived-state паттерн**: база (blob) ⊕ мета-улучшения ⊕ `ActiveUpgrade` → одна
пересборка в `StatsRecomputeSystem`. Обоснование: 15 улучшений мутируют 10+ статов — инкрементальное
применение накапливает ошибки и плохо балансируется.

### 3.6 Events (буферы на singleton `EventHub`)

```csharp
public struct MowedEvent : IBufferElementData             // потребитель: RewardSystem, MowMaskSystem
{
    public byte Kind;                                     // 0 = трава, 1 = цветок
    public float3 Position;                               // без Entity — нет висячих ссылок
}

public struct RewardEvent : IBufferElementData            // потребитель: RewardSystem (LateSimulation)
{
    public Entity Source;
    public RewardKind Kind;                               // MowGrass/MowFlower/RockBlades/RockTree
    public int Xp;
    public int Score;
}

public struct DamageEvent : IBufferElementData            // потребитель: DamageApplySystem (очищает сам)
{
    public Entity Target;
    public Entity Source;
    public float Amount;
    public DamageKind Kind;                               // Blade/RockContact/TreeImpact
}

public struct VfxRequest : IBufferElementData             // потребитель: DebrisSpawnSystem
{
    public VfxKind Kind;                                  // Clippings/Dust/Spark/SpawnDust
    public float3 Position;
    public float3 Direction;
}

public struct AudioRequest : IBufferElementData           // потребитель: AudioEventSystem
{
    public AudioKind Kind;                                // Mow/Hit/Crash/SpawnRoll/Death
    public float3 Position;
    public float Volume;
}
```

Правило: буфер пишется **только из однопоточных контекстов** (main thread / single-threaded job);
параллельная генерация — только двухфазно (`NativeList<T>.ParallelWriter` → склейка в основном потоке).
Каждый буфер имеет ровно одного потребителя и указанную точку очистки (раздел 5.3).

### 3.7 Конфиги (Blob)

```csharp
public struct ConfigRefs : IComponentData                 // singleton, бейкится ConfigAuthoring
{
    public BlobAssetReference<TuningBlob> Tuning;
    public BlobAssetReference<UpgradeCatalogBlob> Upgrades;
    public BlobAssetReference<WaveTableBlob> Waves;
    public BlobAssetReference<ScoreTableBlob> Score;
    public BlobAssetReference<MetaCatalogBlob> Meta;
}

public struct TuningBlob
{
    public BlobArray<float> XpToLevel;                    // пороги уровней
    public float GrassCellSize;                           // 0.45 м
    public int ChunkSlots;                                // 16×16 слотов на чанк
    public int LoadRadiusChunks;                          // 3
    public int UnloadRadiusChunks;                        // 4 (гистерезис)
    public float PanicRadius;
    public float PanicSpeed;
    public float PanicDuration;
    public float BladeRadiusBase;
    public float ComboWindow;
    public float ComboMax;                                // x3
    public float RunDuration;                             // 300 с; завершает забег только смерть (9.1.5)
    public int RockCap;                                   // 20..40
}

public struct UpgradeDefBlob
{
    public FixedString32Bytes Id;
    public FixedString64Bytes Name;
    public byte Rarity;                                   // 0 = обычное, 1 = редкое
    public byte MaxLevel;
    public UpgradeEffect Effect;                          // Kind: StatMul/StatAdd/Flag/Special
}

public struct UpgradeCatalogBlob { public BlobArray<UpgradeDefBlob> Items; }

public struct WaveDefBlob
{
    public float Time;
    public int Count;
    public byte RockKindId;
    public float SpawnInterval;
}

public struct WaveTableBlob  { public BlobArray<WaveDefBlob> Waves; }

public struct ScoreTableBlob                             // таблица опыта/очков из ГДД §8.1
{
    public int MowGrass;        // 1 / 1
    public int MowFlower;       // 10 / 25
    public int RockBlades;      // 20 / 50
    public int RockTree;        // 35 / 100
    public float ComboMin;      // 1.5
    public float ComboMax;      // 3.0
    public int ScorePerCurrency; // 10 очков → 1 валюта (решение 9.1.3)
}
```

### 3.8 Маркировка компонентов (сводная таблица)

| Компонент | Tag | Enableable | Shared | Cleanup | Buffer | Blob | `[ChunkSerializable]` |
|---|:-:|:-:|:-:|:-:|:-:|:-:|:-:|
| `PlayerTag`, `TemplateTag`, `FlowerTag`, `Inactive` | ✓ | ✓ (`Inactive`) | | | | | |
| `GrassChunkId` | | | ✓ | | | | |
| `Panic`, `Mowed` | | ✓ | | | | | |
| `PendingDespawn` | | | | ✓ | | | |
| `ActiveUpgrade`, `UpgradeCard`, все `*Event/*Request` | | | | | ✓ | | |
| `ConfigRefs` | | | | | | ✓ | |
| `ObstacleGridData` | | | | | | | ✓ |
| `RunState`, `Health`, `MowerStats`, `RockState`… | | | | | | | |

---

## 4. СИСТЕМЫ (Behavior Model)

Обозначения: **MT** = main thread (Burst), **Job** = Burst-job, **Par** = параллельный.
Все `ISystem`, кроме явно помеченных managed. Группы — раздел 5.

### 4.1 Initialization

| Система | Тип | Группа/порядок | Query R/W | Планирование | Зависимости и обоснование |
|---|---|---|---|---|---|
| `CoreInitSystem` | ISystem | Init, `OrderFirst` | создаёт синглтоны | MT, Burst | первая: без `RunState`/`EventHub` остальные системы не стартуют |
| `MetaLoadSystem` | ISystem (managed) | Init, после Core | R/W `MetaState` | MT, файл I/O | холодная, managed — вне Burst |
| `TreeScatterSystem` | ISystem | Init, после загрузки Field | R seed (`RunState.Rng`); создание деревьев из шаблона | MT + EntityManager | случайная раскладка с большой мин. дистанцией между деревьями (9.1.9) — выполняется **до** построения obstacle-сетки |
| `ObstacleGridBuildSystem` | ISystem | Init, после TreeScatter | R `TreeObstacle`, R/W `ObstacleGridData` | Job (Burst) | однократно после раскладки деревьев; ячейки + инфляция под радиус камня |
| `PoolInitSystem` | ISystem | Init | R `TemplateTag`, W пулы | MT + ECB | один раз: инстанцирование 64 камней + 512 debris из шаблонов |
| `RunSetupSystem` | ISystem | Init, `OrderLast` | R/W `RunState`, `XpState`, `ComboState` | MT | сброс забега, ресид RNG, пересборка `MowerStats` (StatsDirty) |

### 4.2 Input (`InputSystemGroup`)

| Система | Тип | Группа/порядок | Query R/W | Планирование | Зависимости |
|---|---|---|---|---|---|
| `InputGatherSystem` | ISystem, **managed** | `VariableRate` → `InputSystemGroup` (`OrderFirst`, после `BeginVariableRate…ECB`) | W `PlayerIntent`, R `RunState.Phase` | MT | читает static-состояние `InputReader` (MonoBehaviour); гейт по Phase; edge-trigger рывка |

### 4.3 FixedStep: PrePhysics (`PrePhysicsSystemGroup`, до `PhysicsSystemGroup`)

| Система | Тип | Группа/порядок | Query R/W | Планирование | Зависимости |
|---|---|---|---|---|---|
| `PlayerControlSystem` | ISystem | Fixed/PrePhysics, `OrderFirst` | R `PlayerIntent`, `MowerStats`, `DashState`; W `PhysicsVelocity`, `DashState` | Job, Burst, single | intent → скорость с разгоном; рывок: кулдаун, i-frames нет (ГДД не задаёт). В fixed — чтобы intent→интеграция были атомарны на тик |
| `FlowFieldSystem` | ISystem | Fixed/PrePhysics | R `LocalTransform`(игрок), `TreeObstacle`; R/W `ObstacleGridData` | Job, Burst | пересчёт BFS-окна **только** при смене клетки игрока или сдвиге окна; обоснование: 16k клеток — десятки µs,2–3 раза в секунду |
| `RockBrainSystem` | ISystem | Fixed/PrePhysics, после FlowField | R `RockState`, `RockKind`, `LocalTransform`; W `RockState` | MT, Burst | ≤64 сущностей: переходы Spawn→Roll→Charge→Stunned→пул, таймеры; активация пула (не-структурная) по запросу `WaveDirectorSystem` |
| `RockMoveSystem` | ISystem → `IJobEntity` **Schedule (single)** | Fixed/PrePhysics, после RockBrain | R `RockState`, `RockKind`, flow/grid; R/W `PhysicsVelocity`, `LocalTransform` | Job, Burst, single | steering по flow field + разделение пар камней (O(n²), n≤64 → дешевле, чем гонки параллельных записей); запись только своей скорости |

### 4.4 FixedStep: физика и урон

| Система | Тип | Группа/порядок | Query R/W | Планирование | Зависимости |
|---|---|---|---|---|---|
| Unity Physics `PhysicsSystemGroup` | пакет | Fixed | `PhysicsWorld` | пакет (jobs) | сборка из `LocalTransform`+`PhysicsVelocity`, симуляция, экспорт позиций в `LocalTransform` |
| `CollisionEventSystem` | ISystem + `ICollisionEventsJob` | Fixed/`AfterPhysicsSystemGroup` | события пар; W `DamageEvent`, `VfxRequest`, `AudioRequest` | Job (Burst), single | классификация пар: камень–дерево (урон камню при скорости > порога → Stunned/Dead), камень–косилка (урон косилке, реакция «Отбойник»), косилка–дерево (упор). Данные — из `SystemAPI.GetSingleton<SimulationSingleton>()` |
| `DamageApplySystem` | ISystem | Fixed/`AfterPhysics`, после CollisionEvent | R `DamageEvent`, `Health`, `MowerStats`, `UpgradeFlags`; W `Health`, `RockState`, `PhysicsVelocity`; **очищает `DamageEvent`** | Job, Burst, single | единая точка урона; на смерти камня: `RewardEvent`+`VfxRequest`+`AudioRequest` + перевод в пул (`Inactive`, позиция пула, `PhysicsVelocity=0`). Задержка обработки blade-урона ≤1 шаг физики (≤16 мс) |

### 4.5 VariableRate: `GameplaySystemGroup`

| Система | Тип | Группа/порядок | Query R/W | Планирование | Зависимости |
|---|---|---|---|---|---|
| `GrassChunkStreamingSystem` | ISystem | Gameplay, `OrderFirst` | R `LocalTransform`(игрок); через ECB: instantiate/destroy по `GrassChunkId` | MT + Job(IJobChunk, ECB) | гистерезис (load r=3, unload r=4), бюджет ≤1 чанка/кадр; выгрузка — `PendingDespawn` (1 кадр валидности), загрузка — в `BeginSimECB`; ставит `RegistryDirty(delay=1)` |
| `GrassRegistrySystem` | ISystem | Gameplay, `[UpdateAfter(GrassChunkStreamingSystem)]` | R сущности с `GrassSlot`+`GrassChunkId`; R/W `ChunkRegistryData` | MT | редко (после load/unload): перезапись `SlotToEntity`; delay=1 кадр — ждём playback ECB |
| `GrassPanicTriggerSystem` | ISystem | Gameplay | R `LocalTransform`(игрок), `MowerStats.PanicRadius`; R/W `Panic` (ComponentLookup), R `Mowed` | Job, Burst, single | сканирует слоты решётки в радиусе паники (~150 слотов) → включает `Panic`; O(1)-доступ через реестр |
| `GrassPanicMoveSystem` | `IJobEntity` | Gameplay, `[UpdateAfter(GrassPanicTriggerSystem)]` | R/W `Panic`, `LocalTransform` | Job, Burst, **Par** | steering: вектор от косилки + шум + кламп скорости + возврат в `Origin`; таймер → выкл. `Panic`. Только включённые сущности |
| `MowerBladeSystem` | ISystem | Gameplay | R слоты в радиусе ножей, `LocalTransform`(камни); R/W `Mowed`, `Panic`; W `MowedEvent`, `DamageEvent`, `RewardEvent` | Job, Burst, single | круг решётки (~80 слотов): срез (scale→stubble), комбо-прогресс; overlap-запрос физики по камням в радиусе → `DamageEvent`. Обоснование single: мало слотов + запись в буферы |
| `MowedVisualSystem` | `IJobEntity` | Gameplay, `[UpdateAfter(MowerBladeSystem)]` | R/W `Mowed`, `LocalTransform.Scale` | Job, Burst, Par | стабл-анимация: scale 1→0.5→0 по `TimeLeft`; без structural changes |
| `WaveDirectorSystem` | ISystem | Gameplay | R `RunState`, `ViewBounds`, `ObstacleGridData`; W `RunState`, активация камней, `VfxRequest`, `AudioRequest` | MT, Burst | раз в интервал волны: кольцо **за пределами view-rect** + отступ, мин. дистанция от игрока, клетка не «дерево», лимит `RockCap`; активация из пула — без structural |
| `DebrisSystem` | `IJobEntity` | Gameplay | R/W пул debris (`Inactive` + `LocalTransform`) | Job, Burst, Par | движение, гравитация-заглушка, lifetime → выкл. `Active` |
| `StatsRecomputeSystem` | ISystem | Gameplay, `OrderLast` | R `ConfigRefs`, `ActiveUpgrade[]`, `MetaState`; W `MowerStats` | MT, Burst | по `StatsDirty`-флагу; производные статы — после любого применения улучшения |

### 4.6 VariableRate: `FlowSystemGroup` (не ставится на паузу)

| Система | Тип | Группа/порядок | Query R/W | Планирование | Зависимости |
|---|---|---|---|---|---|
| `GameFlowSystem` | ISystem | Flow, `OrderFirst` | R `RunState`, `Health`, `UiCommand`; W `RunState`, Enabled групп | MT, Burst | машина фаз: уровень → `ChoosingUpgrade` + выключение `GameplaySystemGroup`+`FixedStepSimulationSystemGroup` + генерация карточек; смерть → `RunEnded` |
| `UpgradeChoiceSystem` | ISystem | Flow, после GameFlow | R `ConfigRefs`, `ActiveUpgrade[]`, `RunState.Rng`; W `UpgradeCard[]` | MT, Burst | фильтр пула: уровень < Max, редкость открыта, не максимизировано; если всё максимизировано — карточка «Ремонт/бонус очки» (ГДД §8.2) |
| `UpgradeApplySystem` | ISystem | Flow, после UpgradeChoice | R `UiCommand`, `UpgradeCard[]`; W `ActiveUpgrade[]`, `StatsDirty` | MT, Burst | выбор → инкремент уровня → пересборка статов → снятие паузы |
| `RunEndSystem` | ISystem | Flow | R `RunState`, `ScoreState`; W `MetaState`, запрос сейва | MT | триггер — **только смерть** (`Health ≤ 0`, 9.1.5); конвертация очков → валюта 10 : 1 (`ScorePerCurrency`, 9.1.3); фаза `RunEnded`, managed-запись откладывается в `MetaSaveSystem` |

### 4.7 `LateSimulationSystemGroup` (после обеих step-групп)

| Система | Тип | Группа/порядок | Query R/W | Планирование | Зависимости |
|---|---|---|---|---|---|
| `RewardSystem` | ISystem | LateSim | R `MowedEvent`, `RewardEvent`; W `XpState`, `ScoreState`, `ComboState`, `RunState.LevelUpPending` | MT, Burst | **потребитель всех наград**: очки × комбо, опыт × `XpGainMult`; level-up инкрементит `LevelUpPending`. Стоит после всех производителей (fixed+variable) |
| `DebrisSpawnSystem` | ISystem | LateSim | R `VfxRequest`; W пул debris | MT, Burst | выделение из пула 512; если пул исчерпан — пропуск (дешевле, чем GC) |
| `DespawnSystem` | ISystem | LateSim | R `PendingDespawn`; ECB: `DestroyEntity` (снимает cleanup) | MT + ECB → `EndSimECB` | финализация выгрузки чанков следующим кадром; точка единственного destroy |
| `EventClearSystem` | ISystem | **Presentation, `OrderLast`** | W `EventHub` буферы | MT | очистка буферов **после** всех потребителей (LateSim + Presentation); `DamageEvents` НЕ входит — их очищает `DamageApplySystem` |

### 4.8 `PresentationSystemGroup`

| Система | Тип | Группа/порядок | Query R/W | Планирование | Зависимости |
|---|---|---|---|---|---|
| `CameraSystem` | ISystem | Presentation | R `LocalTransform`(игрок), `RunState`; W `CameraRigState`, `ViewBounds` | Job, Burst | следование+зум+тряска; `ViewBounds` нужен `WaveDirectorSystem` (кросс-групповое чтение — ок, задержка ≤1 кадр) |
| `WheelSpinSystem` | ISystem | Presentation | R `LocalTransform`/скорость игрока; W `LocalTransform` дочерних сущностей колёс | Job, Burst | поворот колёс по линейной скорости — **вся** анимация косилки (решение 9.1.10); дочерние сущности запечены в префабе |
| `UiBridgeSystem` | ISystem, **managed** | Presentation | R `Health`, `XpState`, `ScoreState`, `ComboState`, `RunState`, `UpgradeCard[]`; W UI-представление | MT | dirty-check: обновление DOM только при изменении |
| `AudioEventSystem` | ISystem, **managed** | Presentation, `[UpdateBefore(EventClearSystem)]` | R `AudioRequest` | MT | пул AudioSource, ≤20 вызовов/кадр |
| `MowMaskSystem` (опц., MVP+) | ISystem | Presentation | R `MowedEvent`; W render-texture следа | Job + compute | «след на газоне» (ГДД §2); можно заменить только стабл-геометрией травы |

### 4.9 ASCII-граф зависимостей (ядро петли)

```
InputReaderMono ──static──▶ InputGatherSystem ─▶ [PlayerIntent]
                                                        │
        ┌───────────────────────────────────────────────┤ (кросс-группово, ≤1 кадр)
        ▼                                               ▼
PrePhysics(Fixed):  PlayerControlSystem ─▶ PhysicsVelocity
                    FlowFieldSystem ──────▶ ObstacleGridData.FlowDir
                    RockBrainSystem ──────▶ RockState
                    RockMoveSystem ◀─flow─┘ ─▶ PhysicsVelocity
        │
        ▼
PhysicsSystemGroup ──▶ LocalTransform (игрок/камни/деревья)
        │
        ▼
AfterPhysics(Fixed): CollisionEventSystem ─▶ DamageEvent, VfxRequest, AudioRequest
                     DamageApplySystem ◀───┘ ─▶ Health, RockState, пул камня,
                                                RewardEvent, VfxRequest, AudioRequest
                                                        │
Gameplay(Variable):  MowerBladeSystem ─▶ MowedEvent, DamageEvent, RewardEvent
                     GrassPanic* / MowedVisual / Debris / Streaming / WaveDirector
                     StatsRecomputeSystem ─▶ MowerStats
                                                        │
LateSim:             RewardSystem ◀─ RewardEvent/MowedEvent ─▶ XpState, ScoreState,
                                                        │     ComboState, LevelUpPending
                     DebrisSpawnSystem ◀─ VfxRequest ─▶ пул debris
                                                        │
Flow(Variable):      GameFlowSystem ◀─ LevelUpPending/Health ─▶ пауза групп, RunState.Phase
                     UpgradeChoiceSystem ─▶ UpgradeCard[]
                     UpgradeApplySystem ◀─ UiCommand ─▶ ActiveUpgrade[], StatsDirty
                                                        │
Presentation:        UiBridgeSystem ◀─ Xp/Score/Health/Phase ─▶ UI Toolkit
                     CameraSystem ─▶ CameraRigState ─▶ CameraRigMono
                     AudioEventSystem ◀─ AudioRequest ─▶ AudioSource-пул
                     EventClearSystem ─▶ Clear() всех буферов (кроме DamageEvent)
```

Ключевые инварианты графа:
* награды потребляются **только** в `LateSimulationSystemGroup` (после всех производителей);
* урон потребляется **только** `DamageApplySystem` (сам очищает свой буфер);
* UI влияет на симуляцию **только** через `UiCommand`;
* очистка событий — последним системным в `PresentationSystemGroup`.

---

## 5. ГРУППЫ СИСТЕМ И UPDATE-ПОРЯДОК

### 5.1 Итоговый порядок (high-level ASCII)

```
InitializationSystemGroup
├─ BeginInitializationEntityCommandBufferSystem
├─ CoreInitSystem ─ MetaLoadSystem ─ TreeScatterSystem ─ ObstacleGridBuildSystem ─ PoolInitSystem
└─ RunSetupSystem [OrderLast]
│
SimulationSystemGroup
├─ BeginSimulationEntityCommandBufferSystem        ★ SYNC POINT #1 (загрузка чанков травы)
│
├─ FixedStepSimulationSystemGroup   (Timestep = 1/60, догон ≤ 250 мс)
│   ├─ BeginFixedStepSimulationEntityCommandBufferSystem
│   ├─ PrePhysicsSystemGroup
│   │   ├─ PlayerControlSystem
│   │   ├─ FlowFieldSystem
│   │   ├─ RockBrainSystem
│   │   └─ RockMoveSystem
│   ├─ PhysicsSystemGroup (Unity Physics: build → simulate → export)
│   ├─ AfterPhysicsSystemGroup
│   │   ├─ CollisionEventSystem
│   │   └─ DamageApplySystem
│   └─ EndFixedStepSimulationEntityCommandBufferSystem
│
├─ VariableRateSimulationSystemGroup   (dt кадра)
│   ├─ BeginVariableRateSimulationEntityCommandBufferSystem
│   ├─ InputSystemGroup
│   │   └─ InputGatherSystem
│   ├─ GameplaySystemGroup
│   │   ├─ GrassChunkStreamingSystem
│   │   ├─ GrassRegistrySystem          [After(Streaming)]
│   │   ├─ GrassPanicTriggerSystem
│   │   ├─ GrassPanicMoveSystem         [After(Trigger)]
│   │   ├─ MowerBladeSystem
│   │   ├─ MowedVisualSystem            [After(Blade)]
│   │   ├─ WaveDirectorSystem
│   │   ├─ DebrisSystem
│   │   └─ StatsRecomputeSystem         [OrderLast]
│   ├─ FlowSystemGroup                  ← НЕ выключается на паузе
│   │   ├─ GameFlowSystem               [OrderFirst]
│   │   ├─ UpgradeChoiceSystem          [After(GameFlow)]
│   │   ├─ UpgradeApplySystem           [After(Choice)]
│   │   └─ RunEndSystem
│   └─ EndVariableRateSimulationEntityCommandBufferSystem
│
├─ LateSimulationSystemGroup            ← OrderLast внутри Simulation
│   ├─ RewardSystem
│   ├─ DebrisSpawnSystem
│   └─ DespawnSystem
│
└─ EndSimulationEntityCommandBufferSystem           ★ SYNC POINT #2 (деспавн/финализация)
│
PresentationSystemGroup
├─ BeginPresentationEntityCommandBufferSystem
├─ CameraSystem
├─ WheelSpinSystem
├─ UiBridgeSystem
├─ AudioEventSystem                     [Before(EventClear)]
├─ MowMaskSystem (опц.)                  [Before(EventClear)]
└─ EventClearSystem                     [OrderLast] ─ очистка event-буферов
```

Относительный порядок `FixedStepSimulationSystemGroup` ↔ `VariableRateSimulationSystemGroup` **не
гарантирован** атрибутами (обе `OrderFirst`) — проект спроектирован так, чтобы это не имело значения
(кросс-групповые связи только «читать позднее», не «записать раньше»).

### 5.2 FixedStep vs VariableStep

| Группа | Что идёт | Почему так |
|---|---|---|
| **FixedStep** (1/60 с) | Unity Physics, `PlayerControlSystem`, `RockBrain/RockMove`, `FlowFieldSystem`, `CollisionEventSystem`, `DamageApplySystem` | контакты и интеграция должны быть стабильными и детерминированными по тику; скорость тела = единый источник для физики и ИИ; 60 Гц физики достаточно для аркады |
| **VariableRate** (dt кадра) | ввод, трава (паника/срез/визуал), стриминг чанков, волны, debris, награды-сбор, статы, выбор улучшений | плавность и отзывчивость, нет нужды в фиксированном шаге; «массовая» логика травы не зависит от физики |
| **LateSimulation** | `RewardSystem`, `DebrisSpawnSystem`, `DespawnSystem` | единственное место после **всех** производителей (fixed-итерации + variable) |
| **Presentation** | камера, UI-мост, аудио, след, очистка событий | чисто визуальное, всегда после симуляции |
| **Initialization** | сейв, сетка препятствий, пулы, сброс забега | однократно/редко, до первой симуляции |

Мультиплеера нет → точная перепроизводимость не нужна; фикс-шаг выбран ради стабильности контактов,
а не ради реплеев.

### 5.3 Синхронизация и structural changes

| Правило | Детали |
|---|---|
| Ровно 2 sync point в кадр | загрузка/спавн → `BeginSimulationEntityCommandBufferSystem`; деспавн/финализация → `EndSimulationEntityCommandBufferSystem` |
| Никаких других ECB | `Begin/EndFixedStep…`, `Begin/EndVariableRate…`, `BeginPresentation…` — зарезервированы, новые системы в них не пишут без обоснования в этом файле |
| Пул вместо destroy | камни (64) и debris (512) никогда не уничтожаются: `Inactive` + позиция пула + `PhysicsVelocity=0` → **ноль** structural changes на спавн/смерть |
| Enableable вместо add/remove | `Panic`, `Mowed`, `Inactive` — переключения каждый кадр без перемещения между чанками |
| Единственный destroy | `DespawnSystem` (LateSim) уничтожает `PendingDespawn` — трава чанка переживает кадр, чтобы не оборвать in-flight события |
| Бюджет чанков | ≤1 чанк загрузки + ≤1 выгрузки на кадр, load-ahead на 1 радиус |

### 5.4 Пауза (выбор улучшения / конец забега)

```
phase = ChoosingUpgrade / RunEnded:
  ОТКЛЮЧАЮТСЯ (group.Enabled = false):
    GameplaySystemGroup, FixedStepSimulationSystemGroup   → трава, камни, физика стоят
  ОСТАЮТСЯ ВКЛЮЧЕННЫМИ:
    InputSystemGroup, FlowSystemGroup, LateSimulationSystemGroup,
    PresentationSystemGroup                                → UI, ввод выбора, камера, звук
Возврат в Playing = Enabled = true обратно (UpgradeApplySystem).
```

Обоснование: пауза через отключение групп, а не `Time.timeScale` — в ECS нет «глобального времени»
в привычном смысле, а `Time.DeltaTime` внутри выключенных групп просто не тикает.

---

## 6. ПАМЯТЬ И ПРОИЗВОДИТЕЛЬНОСТЬ

### 6.1 Оценка числа сущностей (MVP: 5000–10000 травинок, 30–50 камней, 60 FPS)

| Домен | Активных | Пул/резерв | Примечание |
|---|---|---|---|
| Трава | 8 000–12 500 (49 чанков × 256 слотов) | создание/уничтожение чанков | решётка 0.45 м, радиус загрузки 3 чанка |
| Цветы | 100–300 | те же чанки | ~1–3% слотов (FlowerParadise → +50%) |
| Деревья | 200–800 | генерируются при старте карты (`TreeScatterSystem`) | статика после расстановки, без стриминга; большая мин. дистанция (9.1.9) |
| Камни | 20–40 | **64** (активация без structural) | лимит волны |
| Debris | 0–512 | **512** | скошенная трава, пыль, искры |
| Игрок | 1 | — | dynamic-тело |
| Шаблоны | 4 | — | `TemplateTag`, `WithNone` в запросах |
| Синглтоны | ~15 | — | `RunState`, `EventHub`, `ConfigRefs`, сетки… |
| **Итого** | **~11 000–14 000** | | запас по потолку MVP — ×2 |

### 6.2 NativeContainer'ы (владение и время жизни)

| Контейнер | Владелец | Allocator | Время жизни |
|---|---|---|---|
| `ObstacleGridData.Blocked` (1 поле поля, ≤1 МБ) | `ObstacleGridBuildSystem` (OnCreate/OnDisable) | Persistent | весь мир |
| `ObstacleGridData.FlowDir` (128×128 = 16 КБ) | то же | Persistent | весь мир, перезаписывается при смене клетки игрока |
| `ChunkRegistryData.SlotToEntity` (`NativeParallelHashMap<int2,Entity>`, ~12k, <0.5 МБ) | `GrassRegistrySystem` | Persistent | весь мир, перезапись при load/unload |
| `RunState.Rng` | в компоненте | — | забег |
| Пер-кадровых аллокаций | **нет** | — | event-буферы — `DynamicBuffer` на `EventHub` |

Обоснование: всё живёт в мирах/системах и не аллоцируется в кадре; `TempJob` не нужен, потому что
никакой job не живёт дольше кадра.

### 6.3 Burst и job-граф

| Слой | Burst | Планирование |
|---|---|---|
| Вся трава, камни, физика-обвязка, награды, flow field | да | `IJobEntity` (Par: паника, стабл, debris), single: сканирование решётки, камни |
| Выгрузка чанка | да | `IJobChunk` + `EntityCommandBuffer.ParallelWriter` |
| Ввод, UI-мост, аудио, сейв | **нет** (managed) | main thread, объём ≤ единицы вызовов |
| Зависимости | внутри группы цепляются через `state.Dependency`; кросс-групповые — не цепляются (правило 5.1), поэтому каждый кадр стартует с готового состояния | |

### 6.4 Chunk-стратегия

| Архетип | Компоненты в одном архетипе | Почему вместе / что отдельно |
|---|---|---|
| **Grass** | `LocalTransform`, `LocalToWorld`, `MaterialMeshInfo`, `RenderBounds`, `GrassSlot`, `GrassChunkId` (shared), `Panic`(E), `Mowed`(E) | один меш+материал → максимальный инстансинг; `Panic/Mowed` — enableable, чтобы не рвать архетип; **shared `GrassChunkId`** — цена: группировка чанков по значению (~50 групп на 12k сущностей), выгружающий запрос становится `SetSharedComponentFilter` + destroy одним вызовом — выгода оправдывает |
| **Flower** | как Grass − `Panic` + `FlowerTag` | отдельный архетип = отдельный меш; цветы просто стоят — без паники и движения (9.1 п.6) |
| **Rock** | `LocalTransform`, `LocalToWorld`, `MaterialMeshInfo`, `RenderBounds`, `PhysicsCollider/Mass/Velocity/GravityFactor`, `Rock`, `RockKind`, `RockState`, `Health`, `Inactive`(E) | толстый архетип допустим: ≤64 сущностей, все читают все поля |
| **Tree** | `LocalTransform`, `TreeObstacle`, `PhysicsCollider`, рендер-поля | статика после `TreeScatterSystem` (9.1.9), без стриминга |
| **Debris** | `LocalTransform`, `MaterialMeshInfo`, `RenderBounds`, `DebrisLife`(E: Active) | пул, без физики |
| **Singletons** | по одному компоненту на entity (`RunState`, `EventHub` + буферы, `ConfigRefs`…) | singleton-запросы дешевле, чем «компактный чанк» |

Чего **нет**: общих shared-компонентов для стиля/материала травы (все и так одинаковые — shared
здесь создал бы лишнее дробление); per-entity `BlobAssetReference` (конфиг один на мир).

### 6.5 Потенциальные узкие места и обходы

| Узкое место | Симптом | Обход (уже заложен) |
|---|---|---|
| Structural changes на спавне/деспавне | фризы на чанках | пул камней/debris без structural; чанки — 1 playback/кадр, бюджет ≤1 чанка, гистерезис |
| Sync point от ECB | ожидание всех job'ов | только 2 точки/кадр, операции батчатся |
| Загрузка чанка травы (256 instantiate) | пик на границе | load-ahead, бюджет, `RegistryDirty(delay=1)` — реестр обновляется вне пика |
| Пересчёт flow field | пик каждую клетку игрока | только по смене клетки, Burst BFS по 16k клеток (десятки µs), окно 128×128, не всё поле |
| O(n²) разделение камней | при росте лимита | n≤64 → ~2k пар, µs; при росте до сотен — заменить на grid (см. 9) |
| Параллельная запись в event-буферы | corruption/гонки | правило однопоточных писателей (3.6) |
| 10k сущностей в рендере | draw/vertex cost | инстансинг одного меша, чанки за пределами видимости не спавнятся, стабл-скрытие через scale |
| HUD UI Toolkit на 60 FPS | GC/UI-layout | dirty-check в `UiBridgeSystem`, обновление только изменённых полей |
| Догон FixedStep после просадки | «шёл снег» | `Timestep`-кэп: ≤4 итераций/кадр (остальное — лаг, не «сыграть всё») |
| Managed-код в горячих путях | GC-пики | managed только в Input/UI/Audio/Save; всё игровое — Burst |

---

## 7. КОНТЕНТ И АВТОРИНГ

### 7.1 Конфиг ГДД → ECS

```
ScriptableObject (баланс, редактор)
  │  Assets/_Project/Config/
  │    GrassTuningSO, MowerTuningSO, WaveTableSO,
  │    UpgradeCatalogSO, ScoreTableSO, MetaCatalogSO
  ▼
ConfigAuthoring : MonoBehaviour (в SubScene «Core»)
  │  Baker<T>: DependsOn(SO) → BlobBuilder.BuildBlobAssetReference<T>()
  ▼
Singleton-компонент ConfigRefs { BlobAssetReference<...> ×5 }
  │  читается всеми системами через SystemAPI.GetSingleton<ConfigRefs>()
  ▼
Burst-джобы (только чтение, одна копия на мир)
```

Обоснование: SO — инструмент дизайнера (инспектор, ссылки, ассеты); Blob — runtime-форма (read-only,
Burst, нет пер-сущностных копий, автоматически валидируется при бейке).

**Правило:** gameplay-данные на конкретную сущность — компонент; глобальные таблицы — blob;
редактируемое «что купить в мета-магазине» — blob + `MetaState` (runtime-прогресс).

| Данные | Формат | Почему не другое |
|---|---|---|
| Таблицы баланса (XP, скорости, радиусы) | `TuningBlob` | общий на всех, читается в Burst; per-entity компонент — расточительно |
| Пул улучшений, волны, скор-таблица | blob-массивы | редкие чтения, нужен доступ по индексу из джобов |
| Прогресс забега (XP, счёт, комбо) | компоненты синглтонов/игрока | меняется каждый кадр |
| Мета-прогресс | `MetaState` + JSON-сейв | managed-мир, пишется редко |

### 7.2 Subscene-структура

```
Assets/_Project/Scenes/
├─ Main.unity                     ← обычный сцена: CameraRig, InputReader, UI Toolkit-документ,
│                                     ссылки на SubScene (не бейкится сама)
└─ SubScenes/
   ├─ Core.unity                  ← ConfigAuthoring (все SO → blobs), шаблоны сущностей
   │                                   (GrassTemplate, FlowerTemplate, RockTemplate, DebrisTemplate),
   │                                   заглушка EventHub-типовой информации
   ├─ Field.unity                 ← земля, игрок, шаблон дерева (TreeTemplate); деревья
   │                                   расставляет TreeScatterSystem при старте поля — случайно,
   │                                   с большой дистанцией, ДО построения obstacle-сетки (9.1.9)
   └─ Meta.unity (опц.)           ← окружение мета-магазина
```

* Стриминг подсцен: `Field` грузится один раз на забег (`SceneSystem.LoadSceneAsync`); трава/камни —
  **не** subscene'ы (runtime-пулы), обоснование: структурных изменений на чанках меньше, чем было бы
  на load/unload подсцен, и проще бюджетировать.
* Baker'ы: `ConfigAuthoringBaker`, `TreeTemplateBaker`, `MowerAuthoringBaker`, `RockTemplateBaker`,
  `GrassTemplateBaker` (+`RenderBounds`, `MaterialMeshInfo` через `RenderMeshUtility.AddComponents`).
* Положение травы в слоте считается **рантаймом** из `GrassSlot.Coord` (хеш-джиттер) — бейк 10k
  травинок не нужен вовсе; выживание вне видимости обеспечивается детерминизмом слота.

### 7.3 Subscene/контент по доменам

| Домен | Источник контента | Механизм |
|---|---|---|
| Поле/игрок | `Field.unity` | baking |
| Деревья | генерация при старте поля | `TreeScatterSystem` + шаблон → `ObstacleGridBuildSystem` (9.1.9) |
| Конфиги/шаблоны | `Core.unity` | baking → blob |
| Трава/цветы | решётка вокруг игрока | runtime instantiate из шаблона, стриминг чанков |
| Камни/волны | `WaveTableSO` + пул | runtime activation |
| Debris/звук | события | runtime пулы |
| UI | UXML/USS + SO-локализация текстов | UI Toolkit |

---

## 8. СТРУКТУРА ПРОЕКТА (папки)

```
Assets/_Project/
├─ Scenes/
│  ├─ Main.unity
│  └─ SubScenes/
│     ├─ Core.unity
│     ├─ Field.unity
│     └─ Meta.unity
├─ Config/                                ← ScriptableObject-конфиги ГДД
│  ├─ GrassTuning.asset
│  ├─ MowerTuning.asset
│  ├─ WaveTable.asset
│  ├─ UpgradeCatalog.asset
│  ├─ ScoreTable.asset
│  └─ MetaCatalog.asset
├─ Scripts/
│  ├─ Game.Core/                          ← asmdef: Game.Core (Data + Simulation, чистый ECS)
│  │  ├─ Components/
│  │  │  ├─ Core/          (RunState, ComboState, Health, MetaState, UiCommand)
│  │  │  ├─ Input/         (PlayerIntent, DashState)
│  │  │  ├─ Field/         (GrassSlot, GrassChunkId, Panic, Mowed, PendingDespawn)
│  │  │  ├─ Combat/        (MowerStats, DamageEvent, RewardEvent)
│  │  │  ├─ Rocks/         (Rock, RockKind, RockState, Inactive, TreeObstacle, ObstacleGridData)
│  │  │  ├─ Progression/   (XpState, ScoreState, ActiveUpgrade, UpgradeCard, UpgradeFlags)
│  │  │  └─ Events/        (EventHub, MowedEvent, VfxRequest, AudioRequest)
│  │  ├─ Systems/
│  │  │  ├─ Groups/        (InputSystemGroup, GameplaySystemGroup, FlowSystemGroup, PrePhysics…)
│  │  │  ├─ Initialization/
│  │  │  ├─ Input/
│  │  │  ├─ Movement/      (PlayerControlSystem)
│  │  │  ├─ Field/         (Streaming, Registry, Panic×2, Blade, MowedVisual)
│  │  │  ├─ Rocks/         (Brain, Move, WaveDirector)
│  │  │  ├─ Pathfinding/   (FlowFieldSystem, ObstacleGridBuildSystem)
│  │  │  ├─ Combat/        (CollisionEventSystem, DamageApplySystem)
│  │  │  ├─ Progression/   (RewardSystem, StatsRecompute, UpgradeChoice/Apply, GameFlow, RunEnd)
│  │  │  ├─ Vfx/           (DebrisSystem, DebrisSpawnSystem)
│  │  │  └─ Presentation/  (CameraSystem, WheelSpin, UiBridge, AudioEvent, EventClear, MowMask)
│  │  └─ Config/           (Blobs: TuningBlob, UpgradeCatalogBlob, WaveTableBlob, ScoreTableBlob)
│  ├─ Game.Authoring/      ← asmdef: Game.Authoring (baker'ы, authoring-MonoBehaviour)
│  │  ├─ Bakers/
│  │  ├─ Authoring/        (ConfigAuthoring, TreeAuthoring, MowerAuthoring, TemplateAuthoring)
│  │  └─ ScriptableObjects/ (классы SO: GrassTuningSO, UpgradeCatalogSO…)
│  ├─ Game.Presentation/   ← asmdef: Game.Presentation (мосты движковых объектов)
│  │  ├─ Camera/           (CameraRig)
│  │  ├─ Audio/            (AudioPool)
│  │  └─ Vfx/
│  ├─ Game.UI/             ← asmdef: Game.UI (UI Toolkit)
│  │  ├─ Hud/
│  │  ├─ UpgradeCards/
│  │  ├─ Results/
│  │  └─ MetaShop/
│  └─ Game.Bootstrap/      ← asmdef: Game.Bootstrap (ICustomBootstrap, InputReader, AssemblyInfo)
├─ Prefabs/                (Mower, Rock, Tree, GrassTemplate, FlowerTemplate, Debris)
├─ Art/                    (Meshes, Materials, Shaders)
├─ Settings/               (URP-ассеты, Entities Graphics settings)
└─ Tests/
   ├─ Game.Core.Tests/     ← EditMode: прогресс, выбор улучшений, сетка/flow, скор-таблица
   └─ Game.PlayMode.Tests/ ← смоук: спавн чанков, пауза, конец забега
```

Учебный код `Assets/Scripts/*` (демо-пример) в целевую структуру не входит.

---

## 9. РИСКИ И ОТКРЫТЫЕ ВОПРОСЫ

### 9.1 Неоднозначности в ГДД — принятые решения

| # | Вопрос | Решение |
|---|---|---|
| 1 | Урон ножами (§7 против §8.3) | Базовый контакт ранит **обе** стороны; «Мульчирующие ножи» **усиливают** урон по камню (`UpgradeFlags.MulchingKnives`) |
| 2 | Комбо | Параметры (окно серии, пороги x1.5–x3, влияние на опыт) — обычные настраиваемые данные в `ScoreTableSO`/`TuningSO`; менять свободно, уточнять не нужно |
| 3 | Курс очки → мета-валюта | **10 очков = 1 валюта** (`ScoreTableBlob.ScorePerCurrency = 10`) |
| 4 | Мета-магазин (6 улучшений) | **Отложено:** состав и эффекты уточнить у меня, когда разработка дойдёт до мета-прогресса; `MetaCatalogSO` остаётся пустым до решения |
| 5 | Финал забега | Пока **только смерть**; таймер-цель и ветка эвакуации не реализуются (`RunEndSystem` триггерится по `Health ≤ 0`) |
| 6 | Цветы | Редкие объекты среди травы, **просто стоят** — не паникуют и не двигаются (архетип Flower без `Panic`) |
| 7 | Поле | **Большое фиксированное** (не бесконечное): статика поля запечена, трава стримится вокруг игрока |
| 8 | Спавн камней | Только **за границей камеры** (кольцо от view-rect + отступ); кусты/холмы как источники не делаются |
| 9 | Раскладка деревьев | Спавним **случайно на карте до формирования сетки**, с большим расстоянием между деревьями: мин. дистанция ≥ 2×(радиус камня + инфляция клетки) + запас. Порядок: `TreeScatterSystem` → `ObstacleGridBuildSystem` |
| 10 | Визуал косилки | **Только поворот колёс** по линейной скорости (`WheelSpinSystem`); прочих анимаций и DOTS Animation не нужно |

**Осталось уточнить:** только п.4 (мета-магазин) — спросить при реализации мета-прогресса.

### 9.2 Сложное в ECS (и как обходим)

| Сложность | Решение |
|---|---|
| **UI** (Toolkit не видит ECS) | односторонний polling-мост `UiBridgeSystem` + командный singleton `UiCommand`; пауза — отключение групп (5.4) |
| **Анимации** | трава/стабл — scale+позиция (чистый ECS); косилка — **только поворот колёс** (`WheelSpinSystem`, 9.1 п.10); камни — процедурный ролл по скорости; DOTS Animation не нужна |
| **Физика с кастомными правилами** | Unity Physics как «контактный детектор» (64 тела + статика), правила — в `CollisionEventSystem`/`DamageApplySystem` (пороги, отбрасывание, замедления); запасной план при просадке: кастомные круг-vs-дерево проверки на grid (тогда Unity Physics выключается) |
| **Стриминг тысяч сущностей** | чанки+решётка+бюджет+гистерезис+пул (6.5) |
| **Производительность pathfinding** | flow field окном 128×128, пересчёт по смене клетки игрока, инфляция клеток; A* не нужен (ГДД допускает оба варианта) |
| **Порядок групп Fixed↔Variable** | правило «нет жёстких кросс-зависимостей» (5.1) — задержка ≤1 кадр заложена в дизайн событий |
| **Сейвы (managed)** | `MetaLoad/SaveSystem` — вне Burst, JSON в `persistentDataPath`, запись только на границе забега/покупки |
| **Сетевой код** | в стеке есть Netcode, в ГДД — одиночная игра; при добавлении мультиплеера придётся пересмотреть предсказание/реплей (см. шапку документа) — **сознательно не проектируем** |

### 9.3 Игровые риски из ГДД §12 → архитектурные ответы

| Риск ГДД | Ответ архитектуры |
|---|---|
| Pathfinding убивает FPS | flow-field-бюджет (6.5), сетка один раз на забег |
| Слишком много сущностей | потолок 14k, инстансинг, LOD-стриминг, пулы (6.1) |
| Убегающая трава раздражает | короткая паника с таймером и возвратом в `Origin`, кламп скорости (`GrassPanicMoveSystem`) |
| Улучшения ломают баланс | derived-state `MowerStats` + blob-таблицы + тесты `Game.Core.Tests` на выбор карточек |
