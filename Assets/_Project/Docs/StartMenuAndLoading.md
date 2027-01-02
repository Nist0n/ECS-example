# StartMenu и экран загрузки

Порядок запуска: `StartMenu` (первая сцена) → кнопка Start → экран загрузки → сцена `Main`
(активируется) → SubScene `Field` (стримится через Entities `SceneSystem`) → экран
загрузки исчезает → трава/чанки появляются, камни (Rock) — только после экрана загрузки.

## Сцены

* `Assets/_Project/Scenes/StartMenu.unity` — первая сцена: кнопки Start/Exit.
  * Start: вызывает `StartGameLoader.LoadGameScene()` (компонент `StartGameLoader`
    назначен на кнопку Start; `Button.OnClick` привязан).
  * Exit: `QuitGameButton.QuitGame()` — в билде `Application.Quit()`; в Editor —
    остановить Play Mode.
* `Assets/_Project/Scenes/Main.unity` — основная сцена (камера, свет, объект `SubScene`
  со ссылкой на `Field.unity`; `AutoLoadScene: 0`).
* `Assets/_Project/Scenes/SubScenes/Field.unity` — SubScene (baked entities: спавнеры,
  настройки чанков, `PhysicsStep`). В Build Settings не входит — включается через
  SubScene-ссылку в `Main`.
  `StartGameLoader` после активации `Main` находит `Unity.Scenes.SubScene` в активной
  сцене и вызывает `SceneSystem.LoadSceneAsync(world.Unmanaged, subScene.SceneGUID)`,
  снимая `DisableAutoLoad`. Пока `Field` не застримится — а также пока в мире вообще нет
  зарегистрированного SubScene (активна `StartMenu`), — системы ждут
  (`SubSceneStreaming.IsStreamingPending`), поэтому дефолтные синглтоны не создаются и
  в меню нет дублей `ChunkStreamingSettings`/`MowerSpawner`.

Build Settings (`ProjectSettings/EditorBuildSettings.asset`): `StartMenu`, `Main`.

## Экран загрузки

`Game.UI.LoadingScreen` создаётся `StartGameLoader.LoadRoutine()`:

* затемнение, заголовок, метка этапа, процент (0→100) и полоса progress;
* минимум `minimumDisplaySeconds = 2` с (`StartGameLoader.minimumDisplaySeconds`);
  пока загрузка идёт, 0..90% отслеживают реальный прогресс сцены, после загрузки —
  плавное заполнение до 100% к моменту активации сцены;
* при `allowSceneActivation = false` Unity держит `progress` на 0.9 и не выставляет
  `isDone`, поэтому готовность определяется по `progress >= 0.9f` (или `isDone`);
* корневой объект `LoadingCanvas` имеет `DontDestroyOnLoad`, поэтому экран переживает
  замену сцены `StartMenu` → `Main`.

Тайминг: первые 2 с — экран до активации `Main`; `Main` активируется, затем запрашивается
загрузка `Field` (SubScene); экран остаётся видным ещё 2 с (задержка после активации);
затем `StartGameLoader` уничтожает экран.

## Камни (Rock)

Первый спавн камней отложен на ~2 с: `Game.Core.Systems.RockLifecycleSystem`
использует `const float FirstSpawnDelay = 2f`. Трава (Field → `ChunkStreamSystem`)
начинает спавн сразу после активации `Main`, потому камни появляются только после
исчезновения экран загрузки.

## Правила проекта

Код не создаёт и не меняет префабы и объекты сцен (префабы/объекты — ручные).
`StartGameLoader` создаёт в runtime только пустой объект-холдер `GameLoader`
(`DontDestroyOnLoad`), чтобы корутина загрузчика пережила замену сцены.
