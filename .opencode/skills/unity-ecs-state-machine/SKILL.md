---
name: Unity ECS State Machine (enableable components)
description: Add or modify an enableable-component state machine in this Unity ECS project (grass Idle/Flee/Dead, mower Idle/Move/Damaged/Dead). Use for new states, transitions, state entry hooks (sounds/VFX), animation switching per state, state-dependent movement, damage/death flows, and for testing state machines in Play Mode via Unity MCP.
---

# Unity ECS State Machine (project ECS-example)

## When to use

- Add a new state machine for an entity (enemy, projectile, pickup, building...) or new states to an existing one.
- Change transition conditions, state-dependent movement, or per-state animation clips.
- Add a state entry hook (sound, VFX, game-over stub, scoring...).
- Debug states that never switch, animation not changing, or job safety errors in state systems.

## Project facts (do not re-research)

- Unity `6000.3.25f1`, Entities `1.4.8`, Unity Physics `1.4.7`, Latios Kinemation + Mecanim V2.
- **Enableable component pattern**: each state is an empty `IComponentData, IEnableableComponent` tag. Exactly one tag is enabled per entity. Switching states toggles enabled bits only — **never structural changes / ECB / AddComponent / RemoveComponent**.
- **No code-created prefabs/scene objects** (see `AGENTS.md`): any object/prefab must be supplied by the user through a Holder authoring component or documented scene setup.
- Dedicated systems per state match only entities with that state tag enabled (query filtering is automatic when a job has an `EnabledRefRO/RW<TState>` parameter).
- State systems live in `FixedStepSimulationSystemGroup`, before `PhysicsSystemGroup`, ordered explicitly with `[UpdateBefore]/[UpdateAfter]`.
- One-shot entry logic (animation request + entry event) is driven by a per-entity `JustEntered` flag in a **separate** data component, not in the state tag.
- Managed sounds/VFX/game hooks run in a separate managed "feedback" system that consumes an entry event buffer on the main thread. Burst state jobs only emit the event.
- Animation switching uses `AnimationUtilities.StartAnimationTransition(new TransitionInfo { TargetClipID, TargetTime = 0, Duration }, animationState, ref transition)` and is guarded so entities without animation components are safe.

## Reference implementations

- Grass (3 states: Idle/Flee/Dead, 10k entities): `Assets/_Project/Scripts/Game.Core/System/Grass/GrassIdleSystem.cs`, `GrassFleeSystem.cs`, `GrassDeadSystem.cs`, `GrassCutSystem.cs`; tags in `Components/Grass/GrassStates.cs`.
- Mower (4 states: Idle/Move/Damaged/Dead, entry points, damage buffer, animation): `Assets/_Project/Scripts/Game.Core/System/Movement/MowerIdleSystem.cs`, `MowerMoveSystem.cs`, `MowerDamagedSystem.cs`, `MowerDeadSystem.cs`, `MowerStateFeedbackSystem.cs`; tags in `Components/Movement/MowerStates.cs`; helpers in `MowerStateUtilities.cs`.

## Recipe: add a state machine

1. **State tags + data** (`Components/<Feature>/<Name>States.cs`):
   - `public struct XIdle : IComponentData, IEnableableComponent { }` (empty!) for each state.
   - `public struct XStateData : IComponentData { public byte JustEntered; /* timers etc. */ }`.
   - Needs components: request/trigger component or buffer, entry event buffer (`public struct XStateEvent : IBufferElementData { public XState State; }`).
   - Keep tags empty: if a job has both `ref XTag` (RW ComponentTypeHandle) and a writable `ComponentLookup<XTag>` for the same type, scheduling throws `InvalidOperationException ... aliasing`. Put mutable state values in `XStateData`, which is only passed as `ref XStateData`.
2. **One system per state** (`[UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]`):
   - `OnCreate`: `RequireForUpdate` on the singleton/config, trigger and own state tag.
   - `OnUpdate`: gather config/input, schedule one Burst `IJobEntity` with `state.Dependency = job.Schedule(state.Dependency);` (single-threaded, never ScheduleParallel).
   - Job `Execute`: own tag as `EnabledRefRW<XState> own`, shared values as `ref XLocalTransform/ref PhysicsVelocity/ref XStateData`, config as plain fields.
   - Transitions: `own.ValueRW = false;` for own state, `OtherLookup.SetComponentEnabled(entity, true/false)` for the others; set `stateData.JustEntered = 1;` on the target transition.
   - Entry handling: `if (stateData.JustEntered != 0) { stateData.JustEntered = 0; RequestClip(...); events.Add(new XStateEvent { State = ... }); }` — called only when the state actually runs (may be next FixedStep if the target system already ran this frame).
   - Priority order inside every state: death request → damage request → normal transitions → entry handling → per-frame behaviour.
   - Lookups: include **only other** state tags + animation (`[ReadOnly] ComponentLookup<AnimationState>`) + writable `ComponentLookup<AnimationTransition>` + `BufferLookup<XStateEvent>`; do not include the own state tag as a lookup.
3. **Spawn/initialization**:
   - Add all state tags + `XStateData`; enable exactly one tag (`SetComponentEnabled<T>(entity, true/false)`), set `JustEntered = 1`.
   - Add the entry event buffer.
4. **Managed entry hooks** (`XStateFeedbackSystem`):
   - `[UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]`, `[UpdateAfter(typeof(XDeadSystem))]`, `[UpdateBefore(typeof(PhysicsSystemGroup))]`.
   - `state.Dependency.Complete();` before reading the event buffer (state jobs append to it).
   - Read buffer, call `switch (state) { ... }` (sounds, VFX, run-end), clear buffer.
   - This is the single place for main-thread reactions; Burst jobs must not touch managed audio/GameObjects.
5. **Animation**:
   - Config (`IdleClipID`, `MoveClipID`/`FleeClipID`, `TransitionDuration`) comes from a baked singleton or per-entity config component (e.g. `MowerSpawner`, `GrassSpawner`).
   - Always guard: `if (!animationStates.TryGetComponent(...)) return;` and same for `AnimationTransition`.
   - Clip IDs are indices in the prefab's `AnimationClipsAuthoring.clips` list. Animated prefabs also need an `Animator` component with an Avatar (Kinemation bakes skeleton clips from it).
6. **Ordering**: list the systems explicitly in `[UpdateBefore]/[UpdateAfter]` chains; keep them all before `PhysicsSystemGroup`. Update any system that references an old control system (e.g. `InputGatherSystem`, `FlowFieldSystem`).
7. **Prefab/scene**: never edit prefabs/scenes via code. If a prefab must carry components, use authoring on the prefab or a Holder + `Assets/_Project/Docs/<Feature>.md` instructions.

## Testing in Play Mode (Unity MCP)

- Refresh/compile with `Unity_RunCommand` + `AssetDatabase.Refresh()`, check `Unity_GetConsoleLogs` for `error CS` and runtime exceptions.
- Real frames must pass (`shell` `Start-Sleep`) between MCP calls; MCP calls are slow (~seconds of game time), so for timer states temporarily set a long duration in the config singleton.
- A state system can be tested without a prefab: create a runtime entity with `PlayerTag`, `LocalTransform`, `LocalToWorld`, `MowerStats`, `PhysicsVelocity`, `MowerHealth`, `MowerStateRequests`, `MowerStateData`, the state tags, and the event/damage buffers; create the config singleton; since `PlayerTag` already exists, `MowerSpawnSystem` skips spawning.
- Verify: enabled flags (`EntityManager.IsComponentEnabled<T>`), `JustEntered` cleared, health/state changes after requests, death sets `RunState.Phase = RunPhase.RunEnded`.
- Stop Play Mode and check console errors after tests.

## Pitfalls checklist

- `ComponentLookup` + `ref` component of the same type in one job → aliasing exception. Move `JustEntered`/timers into a separate data component.
- Missing `using Unity.Collections;` (`ReadOnly`), `Unity.Physics` (`PhysicsVelocity`), `Unity.Mathematics` (`float3`, `float2`, `math`) → compile errors.
- State change to a system that already ran this frame takes effect next frame; zero velocity on leaving Movement states if one frame of drift matters.
- `RequireForUpdate<XState>()` + `EnabledRefRO/RW<XState>` are both needed to restrict the job to enabled entities; without the EnabledRef parameter the job processes entities with the tag disabled too.
- Don't forget to add the event buffer on spawn; `BufferLookup.TryGetBuffer` silently skips if absent (no entry sounds).
- Changing states inside Burst jobs needs writable lookups created in `OnUpdate` (`GetComponentLookup<T>(false)`), read-only ones with `(true)` only for read.
- Existing prefab with `AnimationClipsAuthoring` but no `Animator` will not bake skeleton clips — report this to the user instead of editing the prefab.
- `SkinnedMeshRenderer` with no bones (`m_Bones: []`, e.g. only the mesh child was copied from an FBX without its skeleton) makes Kinemation log `failed to bake a mesh deform data blob ... No deform features were enabled`. The prefab needs the FBX skeleton hierarchy / Animator Avatar — tell the user how to rebuild the prefab, do not edit the prefab asset from code.
- A baker can only call `AddComponent`/`SetComponentData` on entities belonging to its own authoring component (`Baker.CheckValidAdditionalEntity` throws otherwise). To attach a component to a prefab root from a child authoring, bake it on the child's own entity and move/copy it onto the root at runtime in the spawn system (e.g. `Preparation` step in `MowerSpawnSystem` moving `GrassBladeZone` from child to root before `Instantiate`).
- Skinned-mesh animation constants: this project's `Grass.prefab` is a Kinemation skinned mesh with 10k instances in the scene; measure before blaming new state systems — 10k animated skinned meshes can dominate the frame (see MowerSystem.md > Оптимизация). Reduce `GrassSpawner.maxAlive` for profiling/tests.
- If a physics body is spawned from a prefab whose pivot is on the ground, shift the collider center up by half its height (and set `MassProperties.MassDistribution.Transform` accordingly); a box centered at the root at y=0 overlaps the Ground mesh collider and gets launched/tumbled by the solver.
