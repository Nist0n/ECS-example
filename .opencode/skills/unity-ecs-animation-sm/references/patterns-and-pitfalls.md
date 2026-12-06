# Patterns, recipes, and pitfalls

## Adding a new animation clip (no new script)
1. Create the `.anim` asset (or modify an existing one) and set `wrapMode`: `Loop` for cyclic motion, `Once` for one-shot (death).
2. Assign it into `TransformClipAnimationAuthoring.Clips` on the prefab via Unity MCP:
   - `PrefabUtility.LoadPrefabContents(path)` → set array → `SaveAsPrefabAsset` → `UnloadPrefabContents`.
3. Code must call `AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate)` after external file edits so Unity recompiles before `Unity_RunCommand` can see new fields.
4. The baker reuses the same bone list for all clips; missing channels fall back to the authoring rest pose.

## Adding a new state
1. Add a tag in `AnimationStates.cs`: `public struct XxxState : IComponentData, IEnableableComponent {}`.
2. In `TransformClipAnimationBaker`, `AddComponent<XxxState>(root)` and `SetComponentEnabled<XxxState>(root, false)` unless it should be the default.
3. Extend `AnimationStateSystem` (or add a dedicated system with `[UpdateBefore(typeof(TransformClipAnimationSystem))]`):
   - Query must include `.WithOptions(EntityQueryOptions.IgnoreComponentEnabledState)` if it reads/writes several enableable tags at once.
   - Toggle with `EnabledRefRW<XxxState>.ValueRW = ...` — no ECB, no structural change.
4. Use the same transition block so crossfade always works:
```csharp
animation.PreviousClip = animation.CurrentClip;
animation.PreviousTime = animation.Time;
animation.CurrentClip = target;
animation.Time = 0f;
animation.Blend = 0f;
```
5. If the new clip is one-shot, death-style cleanup needs an analogous finish system checking `clip.Loop == 0 && animation.Time >= clip.Duration - 0.001f`.

## Reusing tags across enemy types (cheat sheet pattern)
Do not create `ZombieDeathState` / `SkeletonDeathState`. Combine `DeathState` with a type tag:
```csharp
public void Execute(EnabledRefRW<DeathState> death, in ZombieTag zombie) { ... }
public void Execute(EnabledRefRW<DeathState> death, in SkeletonTag skeleton) { ... }
```

## Verified pitfalls (do not repeat the debugging)
- `AnimationUtility.GetEditorCurves` does not exist in this Unity version. Use `AnimationUtility.GetCurveBindings(clip)` and `AnimationUtility.GetEditorCurve(clip, binding)`.
- Blob arrays must be taken by ref: `ref BlobArray<ClipBoneSample> samples = ref blob.Bones[i].Samples;` otherwise Entities source generator throws `EA0001`.
- `EntityCommandBuffer.ParallelWriter` has **no** `EnableComponent<T>`. Use `Ecb.SetComponentEnabled<T>(sortKey, entity, true)`.
- `LocalTransform.FromPosition(position)` resets scale to 1 and rotation to identity. Copy the prefab `LocalTransform` and use `.WithPosition(position)`.
- Reading/writing `LocalTransform` through `ComponentLookup` in an `ISystem` requires `state.Dependency.Complete()` plus `[UpdateBefore(typeof(UnitMoverSystem))]`, otherwise safety exceptions occur against `UnitMoverJob`/physics export jobs.
- `GrassRun.anim` originally had `wrapMode = Once`; the baker derives `Loop` from `wrapMode`, so it was switched to `WrapMode.Loop`. Always check this when adding a clip.
- Rotation baking via `Quaternion.Euler(euler)` matched Unity's `AnimationClip.SampleAnimation` with `angleDiff = 0`; do not replace it with per-axis quaternion interpolation.
- Imported humanoid FBX clips use quaternion curves `m_LocalRotation.x/y/z/w`, not Euler. The baker now samples both; if a prefab bakes only 1 bone instead of ~28, check the curve filter.
- Kinemation skinned mesh: needs an `Animator` component as a skeleton marker and a valid `Avatar` (set model importer `avatarSetup = CreateFromThisModel`). Material must declare `_latiosCurrentDeformBase` (compute deform) or `_latiosCurrentVertexSkinningMatrixBase` (vertex skinning) or Kinemation reports "No deform features were enabled".
- Hand-written Latios deform shader needs `#define UNITY_ACCESS_HYBRID_INSTANCED_PROP(name, type) UNITY_ACCESS_INSTANCED_PROP(UnityPerMaterial, name)` and must use `TransformWorldToHClip` for deformed vertices (they are already in world/root space); using `TransformObjectToHClip` flattens the model onto the ground.
- MCP `Unity_RunCommand` executes on the Unity main thread. Calling it in a tight loop freezes `Time.frameCount`. Use a real shell `Start-Sleep -Seconds N` between checks in Play Mode.
- MCP tool arguments are case-sensitive (`Code`, `Title`, `Path`, `Contents`, `Uri`, `Level`, `IncludeDiagnostics`, `Action`).

## Useful verification snippets

### Prefab blob sanity (Play Mode)
```csharp
var em = World.All[0].EntityManager;
var hq = em.CreateEntityQuery(typeof(Authoring.CEnemiesHolder));
Entity prefab = em.GetComponentData<Authoring.CEnemiesHolder>(hq.GetSingletonEntity()).RangedPrefab;
CClipAnimation a = em.GetComponentData<CClipAnimation>(prefab);
for (int i = 0; i < a.Set.Value.Clips.Length; i++)
    result.Log("clip[{0}] dur={1} bones={2} loop={3}", i,
        a.Set.Value.Clips[i].Duration, a.Set.Value.Clips[i].Bones.Length, a.Set.Value.Clips[i].Loop);
```

### Runtime states
```csharp
var q = em.CreateEntityQuery(typeof(CClipAnimation), ComponentType.Exclude<Prefab>());
var arr = q.ToEntityArray(Allocator.Temp);
foreach (Entity e in arr)
    result.Log("{0} clip={1} time={2} blend={3} idle={4} run={5} death={6}", e,
        em.GetComponentData<CClipAnimation>(e).CurrentClip,
        em.GetComponentData<CClipAnimation>(e).Time,
        em.GetComponentData<CClipAnimation>(e).Blend,
        em.IsComponentEnabled<IdleState>(e),
        em.IsComponentEnabled<RunState>(e),
        em.IsComponentEnabled<DeathState>(e));
arr.Dispose(); q.Dispose();
```

### Trigger death manually
```csharp
em.SetComponentEnabled<DeathRequest>(someGrassEntity, true);
```

### Asset dependency / rebake check
```csharp
AssetDatabase.GetDependencies("Assets/Prefabs/Grass.prefab", true)
// should include Assets/Animations/Grass/GrassRun.anim and the other clips
```
