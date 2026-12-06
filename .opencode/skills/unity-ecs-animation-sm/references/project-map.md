# Project map — animation & state machine

## Versions / environment
- Editor `6000.3.25f1`; Entities `1.4.8`; Entities.Graphics `1.4.21`; URP; Unity Physics; Input System.
- MCP server `unity-mcp` is connected; tools are used from Code Mode `execute`.

## Runtime data (`Assets/Scripts/Systems/TransformClipAnimationSystem.cs`)
```csharp
public struct CClipBone : IBufferElementData { public Entity Entity; }
public struct ClipBoneSample { public float3 Position; public quaternion Rotation; }
public struct ClipBoneBlob { public BlobArray<ClipBoneSample> Samples; }
public struct ClipAnimationBlob
{
    public float Duration;
    public int SampleRate;
    public byte Loop;                 // 1 = loop, 0 = clamp at last frame
    public BlobArray<ClipBoneBlob> Bones;
}
public struct ClipSetBlob { public BlobArray<ClipAnimationBlob> Clips; }
public struct CClipAnimation : IComponentData
{
    public BlobAssetReference<ClipSetBlob> Set;
    public byte CurrentClip;
    public byte PreviousClip;
    public float Time;
    public float PreviousTime;
    public float Blend;               // 0..1, 1 = only current clip
    public float FadeSpeed;           // 8f => ~0.125 s crossfade
    public float Speed;
}
```
`TransformClipAnimationSystem` is `[UpdateInGroup(SimulationSystemGroup)]`, `[UpdateBefore(UnitMoverSystem)]`, Burst. It calls `state.Dependency.Complete()` before using `ComponentLookup<LocalTransform>`.

## State tags (`Assets/Scripts/Systems/AnimationStates.cs`)
```csharp
public struct IdleState  : IComponentData, IEnableableComponent {}
public struct RunState   : IComponentData, IEnableableComponent {}
public struct DeathState : IComponentData, IEnableableComponent {}
public struct DeathRequest : IComponentData, IEnableableComponent {}
```
All four are added to the baked prefab root; only `IdleState` is enabled by default (done in `TransformClipAnimationBaker` with `SetComponentEnabled`).

## State systems (`Assets/Scripts/Systems/AnimationStateSystem.cs`)
- `AnimationStateSystem`: `[UpdateInGroup(SimulationSystemGroup)]`, `[UpdateBefore(TransformClipAnimationSystem)]`.
  - Query built in `OnCreate` with `WithAll<CClipAnimation, IdleState, RunState, DeathState, DeathRequest, PhysicsVelocity>()` and `WithOptions(EntityQueryOptions.IgnoreComponentEnabledState)`.
  - Job signature includes `EnabledRefRW` for all four tags and `in PhysicsVelocity`.
  - `target = DeathRequest ? 2 : (lengthsq(velocity.Linear) > 0.0025f ? 1 : 0)`.
  - On change: `PreviousClip = CurrentClip; PreviousTime = Time; CurrentClip = target; Time = 0; Blend = 0`.
- `DeathFinishSystem`: `[UpdateAfter(TransformClipAnimationSystem)]`; query `WithAll<DeathState, CClipAnimation>()`; if current clip `Loop == 0` and `Time >= Duration - 0.001f`, destroys entity via `EntityCommandBuffer.ParallelWriter`.

## Authoring (`Assets/Scripts/Authoring/TransformClipAnimationAuthoring.cs`)
- `public AnimationClip[] Clips; public int SampleRate = 30;`
- Baker builds a union of bone paths across all clips, bakes every clip with rest-pose fallback for missing channels, writes `Loop` from `clip.wrapMode`, adds the buffer `CClipBone` and `CClipAnimation`, then adds/toggles state tags.

## Assets
- `Assets/Prefabs/Grass.prefab` — animated prefab, assigned as `rangedPrefab` in `Assets/Scenes/SampleScene/SubScene.unity`.
- `Assets/Animations/Grass/GrassIdle.anim` (Loop), `GrassRun.anim` (Loop), `GrassDeath.anim` (Once).

## Spawn path (`Assets/Scripts/Systems/SpawnerSystem.cs`)
- `[UpdateInGroup(SimulationSystemGroup)]`, `[UpdateBefore(UnitMoverSystem)]`.
- `Spawn()` copies `LocalTransform` from the prefab via `ComponentLookup<LocalTransform>(true)` and only replaces Position; never `LocalTransform.FromPosition` (it resets scale to 1).
- If prefab has `CClipAnimation`, sets a random phase `Time = fmod(phase, clips[0].Duration)` and `Blend = 1`.

## Rebake facts
- Baking is Editor-only. With the SubScene open, changes to authoring data/assets trigger incremental rebake.
- With the SubScene closed, Unity streams the previously baked data; changes appear on open or when entering Play Mode.
- `.anim` assets are tracked dependencies (`AssetDatabase.GetDependencies` shows `GrassRun.anim` for both prefab and SubScene), so editing a clip marks the dependent prefab dirty.
