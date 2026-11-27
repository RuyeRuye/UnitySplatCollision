# Unity Splat Collision

Independent UPM package for SuperSplat SVO collision queries, collision-aware walking/flight, target navigation and layered placement queries. Targets Unity 6000.3. No Gaussian renderer, Collider, PhysX CharacterController, NavMesh, Burst, or extra Web workers are required.

[中文说明](README.zh-CN.md) · [Changelog](CHANGELOG.md) · [Third-party notice](ThirdParty/NOTICE.md)

## Reference and capabilities

Ported from SuperSplat Viewer **1.43.3**, commit `453059cefd395e51444188a9909df0b617e3b819`. Source licenses are retained under ThirdParty.

- AABB/DDA/octree rays, sphere and upright capsule depenetration, occupancy-derived surface normal estimation.
- Fixed 1/60 s walking, at most 10 substeps, accumulated frame input, interpolated display pose, five ground probes and a spring/damper.
- Default capsule: 1.5 m total height, .2 m radius, 1.3 m eye height, .2 m hover. Jump speed 4 m/s, gravity 9.8 m/s². A held jump must be released before another jump.
- Click targets generate the same motor input as manual walking. Arrival < .5 m; progress below .6 m/s for .2 s stops a blocked target. No pathfinding, automatic jumping, slope limit or step offset.
- This is discrete overlap resolution, **not a capsule sweep or CCD**. High speed or thin/missing voxel geometry may permit tunneling. Queries only reflect occupancy actually exported into the SVO.
- `Ready` means data is available; `Held` means the upstream fallback is using a synthetic floor until real collision can engage. Only `Engaged` indicates the real SVO is attached.
- **`Physics.Raycast` does not hit SVO data.** Use this package's APIs. No Rigidbody collision callbacks are generated. This package does not import, generate or configure proxy-mesh physics, including MeshCollider/Rigidbody setups for `.collision.glb` files. Configure Unity physics separately if those interactions are needed.

## Install and assemblies

Choose one installation method; no UPM registry lookup by package ID is required:

- **Git repository:** In **Window > Package Manager > + > Install package from git URL**, enter:

  ```text
  https://github.com/RuyeRuye/UnitySplatCollision.git
  ```

  The package is at the repository root; no `?path=` suffix is needed. Append `#<tag-or-commit>` to pin a published revision.
- **Embedded package:** Copy the repository contents into `Packages/SplatCollision/` so that `package.json` is directly inside that folder. Keep the package's `.meta` files. For a local checkout outside the project, use **Install package from disk** and select its `package.json`.

| Assembly | Responsibility |
| --- | --- |
| SplatCollision.Core | Pure C#, no UnityEngine reference; immutable packed data, queries, motor and target input |
| SplatCollision.Unity | Unity types, coordinate snapshots, loaders, assets, MonoBehaviours and conditional input |
| SplatCollision.Editor | Source importer, UI Toolkit inspectors and SceneView GPU preview |

`SvoPlayerInput` belongs to SplatCollision.Unity and is compiled only when both the Input System package version define and `ENABLE_INPUT_SYSTEM` are present. Enable **Input System Package (New)** or **Both** in Active Input Handling to use it. Unity 6000.3 skips absent name-based assembly references; the optional Unity.InputSystem reference does not make that package mandatory.

Business code can reference only Core and/or Unity. Input System is not a mandatory package dependency. Import **Basic Roaming** from Package Manager for a synthetic room requiring no large external assets.

## Export collision data

Before importing into Unity, export the Gaussian model to SVO collision data with [splat-transform](https://github.com/playcanvas/splat-transform). See the official [collision generation guide](https://developer.playcanvas.com/user-manual/splat-transform/collision/) and [voxel format](https://developer.playcanvas.com/user-manual/splat-transform/voxel-format/). A `.voxel.json` output name also produces its matching `.voxel.bin`. This package needs only that pair; `--collision-mesh` and its `.collision.glb` output are not required. Check `splat-transform --help` for the options supported by the installed version.

### Orientation, units and seed

**Align the model before filling or carving.** Its semantic up direction must point along processing-space **+Y**. Floor filling uses Y as vertical and XZ as horizontal; the carving body is also Y-aligned. The tool does not infer gravity. Bake the orientation in an authoring tool or correct the input with splat-transform's `--rotate`. Rotating the Unity Root afterward cannot repair fill operations performed along the wrong axis. Keep the rendering model and collision export transforms consistent with their Unity mappings.

The recommendations below assume **one data unit equals one meter**. Scale the input or convert all lengths otherwise. `--seed-pos x,y,z` uses the processed model's coordinates. Place it in clear space inside the intended walkable region. For carving it represents a body-center location, not feet or camera-eye position: start about half the carving height above the floor, allowing clearance for voxel rounding. Use the middle of a room indoors, or the body center above a valid standing location outdoors. Avoid walls, below-floor points and out-of-grid positions; check export logs for blocked/outside seed warnings.

### Suggested starting points

Inspect raw occupancy first and add processing as needed. These are starting values, not universal presets; check doorways, thin walls, floors and genuine openings.

| Scene | Starting recommendation |
| --- | --- |
| Indoor roaming | Start with 0.1–0.15 m voxels. For enclosed rooms, try `--voxel-external-fill 1.6`; inspect open doors/windows and incomplete scans for failed enclosure or sealed passages. Add `--voxel-floor-fill 1.0` only for floor gaps, increasing toward 1.6 if needed. Start carving at `--voxel-carve 1.7,0.25`; roughly 1.6–1.8 m height and 0.25–0.35 m radius are useful trial ranges, adjusted to the runtime body. Larger dimensions can exclude narrow doors or low passages. |
| Street / outdoor | Normally leave exterior fill off. Use floor fill only to patch ground gaps or fill beneath the ground, checking bridges, underground areas and stacked levels for unwanted filling. Existing wall collision can use raw occupancy without filling; add carving when a seed-connected walkable region needs cleanup. Carving is not an anti-tunneling switch and cannot reconstruct missing scanned walls. |
| City / large area | Start at 0.2–0.5 m, or crop to the target block with `--filter-box xMin,yMin,zMin,xMax,yMax,zMax` before increasing local detail. Coarse voxels can lose thin walls or narrow passages; inspect the resulting collision. |

Exterior-fill size is a gap-sealing dilation distance; floor-fill size controls XZ gap patching. **Neither is a character height.** Carving uses seed connectivity, not NavMesh baking; disconnected regions may no longer remain traversable.

With splat-transform installed, this example exports a Y-up, meter-scaled room with ground near Y=0 and `(0,0.9,0)` inside the room. Replace paths, seed and settings for the actual input:

```sh
splat-transform room.ply --voxel-size 0.1 --seed-pos 0,0.9,0 --voxel-external-fill 1.6 --voxel-carve 1.7,0.25 scene.voxel.json
```

**Avoid applying 0.05 m blindly to large extents.** Fill/carve mutable grids address 4×4×4 voxel blocks, approximately `ceil(Lx/(4s)) × ceil(Ly/(4s)) × ceil(Lz/(4s))` blocks for grid extents `L` and voxel size `s`. The tool rejects more than `2^32` blocks (see the upstream [mutable-grid checks](https://github.com/playcanvas/splat-transform/blob/main/src/lib/writers/write-voxel.ts)): 500×500×200 m at 0.05 m is about 6.25 billion blocks. Not every scene spanning hundreds of meters exceeds this limit; height extent, grid alignment and outliers matter. Memory-safety or output-format limits may be reached earlier. Crop, remove outliers or use coarser voxels rather than estimating feasibility from the final sparse BIN size alone.

## Editor setup

1. Keep both `scene.voxel.json` and `scene.voxel.bin`. BIN has no self-describing header.
2. Select the voxel JSON and use **Assets > Splat Collision > Create Source From Voxel JSON**. The resulting `.svocollision` source imports to a packed `SvoCollisionAsset`; original JSON/BIN importers are not replaced.
3. Add `SvoCollider`, assign the asset and shared scene **Root**. Default calibration maps Viewer Y-up/right-handed to Unity by flipping Z. Select the collider or Root to see occupancy in Scene view; enable Show When Unselected for persistent display.
4. Add `SvoCharacterController`, set its source and **Eye Transform**. This Transform represents the camera eye, not the feet. Remove/disable other scripts that write this pose.
5. Optionally add/configure `SvoClickToMove` and `SvoPlayerInput`. Call their `Configure` APIs or bind serialized fields.

Source manifests store both source asset GUIDs. Edit the single importer binding panel and use Unity **Apply/Revert**; the asset panel only displays packed-data statistics. Editing does not immediately rewrite the manifest:

```json
{ "metadataGuid": "<JSON asset GUID>", "binaryGuid": "<BIN asset GUID>",
  "metadataHint": "scene.voxel.json", "binaryHint": "scene.voxel.bin" }
```

GUIDs are authoritative; hints never act as fallback references. Moving/renaming either source preserves its identity. Deleting/recreating the same filename with a different GUID requires rebinding. Filename-based manifests are not supported; recreate or rebind them using GUID-based source references.

Package source files use their resolved physical paths. Git/registry packages are read-only: create an editable source manifest under Assets rather than modifying Library/PackageCache. Invalid bindings or write failures leave the draft unapplied; Revert restores saved bindings.

The imported SO serializes **complete metadata and packed bytes**. A built Player referencing it does not need original files or StreamingAssets. Clean Editor reimport still needs the original source assets; a cached import is not a backup. Ordinary JSON/BIN importers are untouched.

## Coordinates and units

`WorldFromRaw = Root × Calibration × AxisMap × VersionCorrection`.

Missing/1.0 versions require raw X/Y negation; 1.1 does not. This is applied once by the Core query contract. Explicit axes can include a reflection; the Root's full ancestor matrix must be affine, orthogonal, positive uniform scale, with no shear or accidental reflection. Custom axes use each output axis exactly once. Root destruction makes queries fail until explicitly reconfigured; it never silently falls back to world space.

Unity API radii, heights and distances use world units. Capsules align with the mapped data Up, not necessarily global Y. `SvoCollisionInstance` accepts a world-from-**canonical** matrix: do not also apply the metadata version correction to it. Root motion carries canonical actor and target state along; uniform scale changes recompute world-unit dimensions and reseed grounding. Reflected matrices are not converted directly into Quaternions; camera rotation is rebuilt from semantic forward/up.

## Core organization and API

Core uses upstream module responsibilities and terminology with C# types and PascalCase naming. `SvoVoxelCollision` implements collision queries; `SvoWalkMotor` and `SvoFlyMotor` integrate movement; `SvoWalkSource` and `SvoFlySource` generate target-navigation input. Core methods use canonical coordinates. Unity wrappers provide world-space queries and component scheduling. See [Porting architecture](ThirdParty/PORTING.md) for module correspondence and adaptations, and [Changelog](CHANGELOG.md) for API changes.

```csharp
var collision = new SvoVoxelCollision(data);
collision.QueryRay(canonicalOrigin, canonicalDirection, maxParameter, out var hit, exitSolid: true);
// QuerySphere / QueryCapsule return a bool and an out SvoVector3 push.
var motor = new SvoWalkMotor();
motor.Attach(collision);
motor.Enter(canonicalEye);
var walkSource = new SvoWalkSource();
walkSource.NavigateTo(canonicalGoal);
SvoWalkInput frame = walkSource.Update(dt, motor.DisplayPosition, motor.Yaw);
motor.Update(dt, frame);
```

## Runtime API

```csharp
using SplatCollision;
using UnityEngine;

// Invoke async Unity APIs on the main thread. Provide local paths or real URIs.
await collider.LoadAsync(jsonUri, cancellationToken: cancellationToken); // .voxel.bin inferred, query/fragment retained
// Pass binaryLocation explicitly for nonstandard names or a different BIN URL.
if (collider.Raycast(new Ray(origin, direction), out var hit, 100f, exitSolid: true))
{
    Vector3 normal = collider.EstimateSurfaceNormal(hit.Point, direction);
}
character.SetMoveInput(new Vector2(right, forward));
character.AddLookDelta(new Vector2(lookRightDegrees, lookUpDegrees));
character.SetJumpHeld(jumpHeld);
clickToMove.TryNavigate(new Ray(origin, direction));
character.TryTeleport(new Pose(eyePosition, rotation));
character.SetPaused(uiOpen);
```

Use `SvoCollisionLoader.Load/LoadFile/LoadAsync`, `SvoCollisionData.Read/FromBytes`, and `SvoCollisionInstance` without GameObjects. `ResolveCapsule(center, totalHeight, radius, out push)` uses **total height**; Core `QueryCapsule` takes **internal segment half-height**. Unity rays normalize their input direction, so maxDistance remains a world distance.

For custom scheduling, disable `UpdateAutomatically` and call `Tick(dt)` yourself. Core `SvoWalkInput.FromAxes` converts normalized keyboard axes to frame movement deltas; direct `MoveRight/MoveForward` fields are deltas, not m/s. Read Motor.Position (authoritative eye), DisplayPosition, Velocity, Grounded and Engagement separately.

Async loading uses native file APIs when supported and UnityWebRequest for HTTP, Web and Android StreamingAssets. A Player cannot load an arbitrary Editor `Assets/` path. Host both JSON and BIN with correct CORS when using remote Web assets. New requests supersede old ones; unload/disable/destroy cancels pending work; cancellation propagates to the caller. A failed replacement leaves the prior data intact and reports Failed/LastError. The caller must handle exceptions. Loading pauses wrapper queries/movement until a complete, validated replacement can commit. Data access validates word counts, references, tree structure, version, bounds and lengths.

## Memory ownership and loading

- `FromBytes` and `CopyFrom(byte[]/ReadOnlyMemory<byte>/ReadOnlySpan<byte>)` isolate caller mutations with one final managed copy.
- `TakeOwnership(byte[])` validates without copying: caller relinquishes mutation and pooling rights.
- `Borrow(ReadOnlyMemory<byte>)` retains an array-backed slice, including unaligned offsets, without copying. Every mutable alias must remain unchanged until **all consumers** finish. Readonly is not immutability. Disposable/custom MemoryManager backing is rejected.
- Unity `Load(json, NativeArray<byte>)` and its `.ReadOnly` overload synchronously copy directly into final Core storage, without intermediate `ToArray`. Caller may dispose input after return and remains its owner on failure. Persistent Native pointer borrowing is deliberately not offered.
- `PackedBytes` is a nonallocating readonly view. `Unload` drops one reference, not other users' data.
- Async files fill one exact final BIN array. Native HTTP/Android use a reusable 64 KiB DownloadHandlerScript chunk. Web uses DownloadHandlerBuffer and takes its managed `data` array as final Core storage. The engine response buffer and browser buffering can coexist with that array. Progress/Content-Length checks abort oversize responses, but **cannot impose a hard peak-memory bound on browser/engine buffers**. This is not end-to-end zero-copy.
- Async metadata is capped at 1 MiB, packed downloads at 256 MiB. Exact lengths, EOF and structure are checked. A shared bitset validator yields on a main-thread budget; no worker is added.

```csharp
var independent = SvoCollisionLoader.Load(json, nativeBytes.AsReadOnly());
var borrowed = SvoCollisionLoader.Borrow(json, stableArray.AsMemory(offset, length));
var owned = SvoCollisionLoader.TakeOwnership(json, exclusivelyOwnedArray);
```

## Layered placement queries

```csharp
var workspace = new SvoPlacementContext(); // reuse, one live operation at a time
var request = new SvoWorldPlacementRequest(poiWorldPoint, radius: 3, below: 2, above: 2,
    kind: SvoPlacementKind.Standable);
var result = await source.FindPlacementAsync(workspace, request, cancellationToken);
if (result.Search.Status == SvoPlacementStatus.Found)
    character.TryTeleport(new Pose(result.EyePosition, worldRotation), adjustPosition: false);
```

Core takes canonical-unit `SvoPlacementRequest` through `context.Search` or `Begin/Step`. Unity `FindPlacement` extensions accept an instance or component; async component searches detect data/mapping replacement and cancellation. Vertical ranges follow mapped data Up. Results separate surface, foot, capsule center, eye, normal, distance and readonly diagnostics. These are pure queries; they do not move an actor or change POI anchors.

- **Surface:** exposed voxel-face centers.
- **Ground:** Up-facing exposed faces, retaining multiple floors in the same column.
- **Standable:** disk-footprint support, height-spread/slope filtering and strict capsule clearance within the known grid.
- **LocallyReachable:** floor-aware four-neighbor connectivity from a legal foot anchor in the finite domain. Transitions check a conservative swept AABB and the entire swept support rectangle. Valid narrow/stepped paths may be rejected; endpoint checks or sparse samples are not presented as continuous collision proof.

`Found` proves nearest only among the completed eligible **sampled domain**, not continuous global space. `NotFoundInDomain`, `SearchLimit`, `InvalidInput/InvalidAnchor`, `Stale`, `Cancelled` and `InProgress` are distinct. Partial candidates are unproven. Internal voxel/candidate/edge/body-to-voxel limits bound work and can return SearchLimit. Tie order is deterministic enumeration order (canonical Z/Y/X, then face order).

There is **no building/outdoor semantic label**. An outdoor anchor filters connected regions, not every indoor area. This is not NavMesh, automatic path following or click-around-obstacle navigation; POI CSV/geographic anchors are never rewritten automatically.

`OverlapsSphere/OverlapsCapsule` stop at the first strict geometric penetration; tangency is clear. Existing `Check*` keeps the iterative resolver's effective-correction tolerance, including in the upstream motor.

## Spawn adjustment and collision flight

`AdjustSpawn` defaults true on Walk/Fly. Initial entry, data replacement, re-enable and dimensions/unit changes use it; ordinary ticks do not rerun spawning. False skips walking StandOnFloor/Fit or flight free-sphere spawning, retaining the entry pose while reporting Held/Engaged honestly. Normal subsequent movement can still move the pose. Core Walk `Enter` has an overload accepting an explicit adjustment flag. `TryTeleport(pose)` uses the default adjustment behavior; `TryTeleport(pose, false)` disables adjustment for one operation. The whole pose is validated before mutation.

Add/configure `SvoFlyController`, `SvoClickToFly` and `SvoRoamingController` alongside Walk. The coordinator enables one eye writer, cancels both targets and clears old input/motion when switching; use it for UI pause and POI teleport. `TrySetMode(SvoRoamingMode.Fly)` changes locomotion, not Browse/FirstPerson mouse interaction.

Fly has a .2 m camera sphere, full forward/right/up basis, no gravity and frame-driven motion. `SvoSphereMover` ports the nine-ray approximate sweep, .001 m skin, three slide iterations, sphere resolve and last-clear fallback. **This is not exact sphere CCD.** Entry searches voxel-spaced Chebyshev shells within three radii; pathological body/resolution ratios are internally bounded, and failure remains Held. Late collision arriving inside geometry is held until the camera reaches clear space, not forcibly teleported.

`SvoFlySource` provides three-dimensional turning, acceleration/braking, .75–4 m FOV-dependent standoff and .25 m/s-for-.5 s blocked cancellation, without pathfinding. WASD/QE flight has .992/.993 keyboard acceleration/deceleration smoothing and Shift x4/Ctrl x.25. Walk retains fixed-step integration and x2/x.5 modifiers.

Both click components expose `MarkerStyle`: visibility, color/alpha, world radius/width and surface offset. Runtime edits apply on the next active draw; invalid values hide the ring. A shared internal 48-point unit circle, one point buffer per ring and batch SetPositions avoid per-point updates and static-frame recomputation. Segment count and internal budgets are not public tuning.

## Performance and preview contracts

Queries capture one readonly packed reader, cache local terminal/leaf regions, and skip uniform-region occupancy lookups. Ray traversal deliberately keeps scalar boundary additions to preserve floating-point grouping, Z/Y/X tie order and raw exit-cell identities; it does not multiply-step across boundaries. Resolver candidate order and solver tolerances remain unchanged. Hot query paths use local readers and value types without per-query managed scratch buffers.

Mapping caches compare actual Root identity/matrix, mapping identity and every mutable field, not frameCount or Transform.hasChanged. Inverses, raw matrices and bounds are reused, including same-frame changes and recovery from invalid mappings.

Editor GPU word buffers are shared per Data reference. Output textures/cache keys remain separate per source/SceneView/mapping. Uploads use a reusable 64 KiB chunk, not another full uint payload. Static views reuse dispatch results; closed views, hidden/removed sources and reload release resources. Counters report resource/submission counts, **not GPU execution time**. Full visualization remains Editor-only; non-compute fallback is a bounded local wire preview.

Test assemblies are conditional on Unity Test Framework being installed. The package itself does not require NUnit or Input System. Benchmark results depend on the platform and workload; see the consuming project's validation record for executed measurements and coverage.

## Input and UI integration

Browse is the default: free cursor, left-drag look, short left-click walk, WASD/arrows, Space jump, Shift/Ctrl speed modifiers. FirstPerson explicitly locks the cursor and disables pointer click-to-walk; Esc returns to Browse. Assign `SvoPlayerInput.IsPointerBlocked` from your UI layer and use `SetUiMode/ResumeNavigation` for modal pauses. The package does not reference UGUI. Host web templates must not independently force pointer locking on a Browse entry button.

## Validation and reproduction

The pinned fixture exercises 200 rays, 100 sphere/capsule queries, 360 mixed-rate walk frames and 40 navigation frames at 1e-8 tolerance. The generator executes unmodified upstream TypeScript with a minimal PlayCanvas value-math shim and refuses a different upstream commit. Reproduce from the package directory:

```sh
node Tools~/Reference/generate.mjs <local-supersplat-viewer> Tests/Fixtures/upstream-1.43.3.json
dotnet run --project Tools~/CoreChecks/CoreChecks.csproj -- Tests/Fixtures/upstream-1.43.3.json
```

Tools~/IsolationChecks compiles Core, Unity and the sample runtime against only three Unity engine modules, with no renderer, geography, input, physics, or project assembly reference. Tools~/PlayerSmoke documents the native/Web real-data smoke harness and its localhost-only browser runner. Tools~ is not imported by Unity.

The fixture covers numerical behavior, not platform integration. Unity lifecycle tests, engine-only compilation checks and the native/Web smoke harness provide separate coverage. The fixture has no Fly frame sequence. Executed test counts, platform versions, measurements and untested scenarios are recorded in the consuming project's validation documentation.

## Runtime coordination, spawn and destination space

`SvoRoamingController.Mode` reports the **applied** mode. `TrySetMode` and Play-mode Inspector changes share the transition; Inspector requests reconcile before the input adapter's Update. Switching owns exactly one eye writer, cancels old targets, clears motion, keeps pause and enters the next ready data without reapplying automatic spawn adjustment. Repeating an already applied mode is idempotent. Look remains mapped yaw/pitch, not a free-roll camera.

`ActiveController` (`ISvoRoamingController`) and `ActiveNavigation` (`ISvoNavigation`) provide common lifecycle access; the different Walk/Fly motors and movement axes remain concrete. Reset/Awake/Configure fill missing local references only and never scan the whole scene or replace explicit assignments. Ambiguous sources/cameras require configuration.

Click speed is `target business multiplier × controller SpeedMultiplier × live input modifier`, applied once before target movement generation. Shift/Ctrl affect an ongoing click target rather than freezing their value on click. Modifier-only changes retain turning/braking state. Fly acceleration/deceleration and FOV standoff are not scaled as arbitrary displacement.

```csharp
roaming.TrySetMode(SvoRoamingMode.Fly);
roaming.ActiveNavigation?.TryNavigateTo(worldPoint, worldNormal);
roaming.CaptureSpawn(); // optional explicit replacement after initialization
bool restored = roaming.TryResetToSpawn(); // precise, no automatic relocation
// roaming.TryResetToSpawn(adjustPosition: true); // explicitly request local spawn adjustment
```

The shared initial spawn is source-relative canonical position/yaw/pitch. POI teleports, mode switches and data revisions do not overwrite it; the same Root's translation/rotation/uniform scaling carries it. Changing the source makes it unavailable until explicitly captured again. Reset recomputes engagement instead of restoring old velocity, jump latch, last-clear or synthetic floor; UI pause is preserved. Standalone controllers expose the same spawn operations. `TryInitialize()` enters ready data without advancing time, including while paused.

```csharp
var request = new SvoWorldPlacementRequest(poi, 5, 2, 2,
    kind: SvoPlacementKind.Standable,
    requiredSpace: SvoWorldPlacementSpace.Cylinder(.4f, 1.8f),
    preferredSpace: SvoWorldPlacementSpace.Box(new Vector3(2, 1.8f, 2)));
var result = await source.FindPlacementAsync(workspace, request, cancellationToken);
if (result.Search.Status == SvoPlacementStatus.Found)
    Debug.Log(result.Search.MeetsPreferredSpace);
```

Search radius is the candidate domain; body dimensions are the actual actor; required/preferred volumes are extra **destination** space. The entire volume must be clear and its entire horizontal projection supported within the known grid. Box sizes/foot-relative Bounds offsets use world lengths along **mapped data axes**, not fixed world XYZ. Required space is mandatory; completed searches choose the nearest preferred candidate if one exists, otherwise the nearest required-only candidate. No arbitrary distance weight is used. Only Standable/LocallyReachable accept these standing-space constraints. Local connectivity keeps real-body-sized doorway nodes: extra destination space does not remove a narrow passage. `SpaceChecks` is a diagnostic, not a tuning budget; excessive work returns SearchLimit, never a proven best result. Empty exported voxels carry no scan-confidence guarantee, so this cannot repair missing captures or infer indoor/outdoor semantics.

The packed SO has no serialized JSON/BIN Object references. Import GUID dependencies do not by themselves include the original payloads in a Player. Independently referencing the originals, Resources/StreamingAssets/Addressables rules, or creating several distinct self-contained assets from the same bytes can still duplicate data; this is not a global deduplication service. See the validation record for actual build-report checks.

[Upstream correspondence and maintenance boundaries](ThirdParty/PORTING.md).
