---
name: Unity ECS Animation & State Machine
description: Work on the ECS-example Unity project's animation system and enableable-component state machine (Idle/Run/Death). Use for tasks about ECS animation, clip baking into BlobAssets, crossfades, adding/changing animation states, spawn transforms, or verifying animation in Play Mode in this project.
---

# Unity ECS Animation & State Machine (project ECS-example)

## When to use

- Add/change an animation clip or an animated prefab in this project.
- Add a new animation state (Idle/Run/Death now), transitions, or a death trigger.
- Debug wrong scale of spawned prefabs, non-working animation, stale baked clips, or crossfade issues.
- Verify animation/state behaviour through the connected Unity MCP server.

## Project facts (do not re-research each time)

- Unity `6000.3.25f1`; `com.unity.entities 1.4.8`; `com.unity.entities.graphics 1.4.21`; URP 17.3; Unity Physics; Input System.
- Animation is **pure ECS/Burst**, no third-party animation package. Latios/Kinemation was installed for a skinned-mesh experiment and then fully removed by user request; do not reinstall without asking.
- State machine follows the user's ECS cheat sheet: state = **enableable component tag**; only one of the state tags is enabled; switching = `EnabledRefRW<T>.ValueRW`, never a structural change / ECB.
- Clips are baked into one shared `BlobAssetReference<ClipSetBlob>` per prefab. Instances store only indices/time/blend.
- Rotation is baked as `Quaternion.Euler(euler)` sampled from `localEulerAnglesRaw.*`, position from `m_LocalPosition.*`. This was verified to match `AnimationClip.SampleAnimation` exactly.
- Crossfade: `FadeSpeed = 8` (~0.125 s), `math.lerp` for position + `math.slerp` for rotation between previous/current clip.
- `Grass.prefab` is assigned as `rangedPrefab` in `SubScene.unity`. Its root scale is copied on spawn (it was 24.78 originally; check current value before assuming).

## Core file map

- `Assets/Scripts/Authoring/TransformClipAnimationAuthoring.cs` — baker; `AnimationClip[] Clips` ordered `[Idle, Run, Death]`; also adds all state tags and enables only Idle.
- `Assets/Scripts/Systems/TransformClipAnimationSystem.cs` — runtime types (`CClipAnimation`, `ClipSetBlob`, `CClipBone`) and the Burst player with crossfade + loop handling.
- `Assets/Scripts/Systems/AnimationStates.cs` — `IdleState`, `RunState`, `DeathState`, `DeathRequest` (all `IComponentData, IEnableableComponent`).
- `Assets/Scripts/Systems/AnimationStateSystem.cs` — decides state from `PhysicsVelocity.Linear` and `DeathRequest`, toggles tags, starts transitions; `DeathFinishSystem` destroys after the non-looping death clip.
- `Assets/Scripts/Systems/EnemyClickDestroySystem.cs` — click enables `DeathRequest` instead of immediate destroy.
- `Assets/Scripts/Systems/SpawnerSystem.cs` — copies prefab `LocalTransform` (do not use `FromPosition`) and randomizes animation phase.
- Clips: `Assets/Animations/Grass/GrassIdle.anim`, `GrassRun.anim`, `GrassDeath.anim` (`Run` = Loop, `Death` = Once). Baker supports both `localEulerAnglesRaw.*` and quaternion curves `m_LocalRotation.*` plus `m_LocalPosition.*`.
- Current Holder: `Grass.prefab` is assigned to ranged/melee/green/purple; yellow remains the old `EnemyYellow.prefab`. `Grass.prefab` has 3 cube clips `[Idle, Run, Death]` (5 animated bones each). `GrassEnemy.prefab` and its FBX remain in the project but are unused.

## Quick workflow

1. Read `references/project-map.md` if you need exact component/system signatures.
2. Read `references/patterns-and-pitfalls.md` before editing systems.
3. Make code changes with the file tools; force Unity to see them with `AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate)` via MCP `Unity_RunCommand`.
4. Change prefab assets through Unity MCP (`PrefabUtility.LoadPrefabContents` → modify → `SaveAsPrefabAsset` → `UnloadPrefabContents`), not by hand-editing YAML when possible.
5. Verify in Play Mode with `Unity_RunCommand`; let real frames pass with a shell `Start-Sleep` between calls (tight MCP loops block the editor main thread and freeze `Time.frameCount`).
6. Check `Unity_GetConsoleLogs` for compile/safety errors at the end; stop Play Mode.

## MCP usage notes

- Tools are called from `execute` as `tools["unity-mcp"].Unity_RunCommand({Code, Title})`, `Unity_GetConsoleLogs({})`, `Unity_ManageEditor({Action, WaitForCompletion})`.
- Tool argument names are **case-sensitive**: `Code`, `Title`, `Path`, `Contents`, `Uri`, `Action`, `Level`, `IncludeDiagnostics`. A lowercase `code` fails with "Missing key".
- If a call returns `Unity not detected (no fresh discovery files found)`, simply retry once.
- `Unity_RunCommand` runs C# in a temp `CommandScript : IRunCommand` class; use `result.Log(...)` and `using Unity.Entities/Unity.Collections/Authoring/Systems` as needed.

## References

- `references/project-map.md` — exact types, fields, ordering, and what each system does.
- `references/patterns-and-pitfalls.md` — recipes for new states/clips, transition code, and all discovered traps.
