# Unity Splat Collision

A standalone Unity **6000.3** UPM package for SVO collision queries, Viewer-style walking/flight, target navigation and single-SVO placement searches. No Gaussian renderer, PhysX, NavMesh, Burst or extra Web worker is required. An optional, separately installed **Unity Physics Extension** adds native environment queries.

[中文说明](README.zh-CN.md) · [Changelog / upgrade notes](CHANGELOG.md) · [Third-party notice](ThirdParty/NOTICE.md)

**Start here:** [Install](#install) → [Minimal setup](#minimal-setup) → [Runtime API](#runtime-api).

**Topics:** [Body and native physics](#body-and-optional-native-physics) · [Coordinates and export](#coordinates-and-export) · [Placement](#layered-placement-queries) · [Loading](#loading-and-memory-ownership) · [Development](#architecture-and-development).

## Capabilities and boundaries

The algorithm baseline is SuperSplat Viewer **1.43.3**, commit `453059cefd395e51444188a9909df0b617e3b819`, with its MIT notices retained.

| Area | Provides | Does not provide |
| --- | --- | --- |
| SVO queries | AABB/DDA/octree rays, solid-origin/exit queries, sphere/upright-capsule correction, occupancy-derived normals | Triangle-mesh normals or collision with unexported geometry |
| Walk / Fly | Viewer motors, jump, shared click navigation, pause, teleport and spawn reset | Standard KCC slope/step rules, pathfinding, automatic jumping or exact CCD |
| Composition | Registered SVO/native sources, scoped queries, explicit completion and residual evidence | General multi-source solid-union exits or automatic combined Placement |
| SplatBody | Limited linear motion against environments, gravity and contact-constrained sliding | A Rigidbody replacement or Body–Body dynamics |

**Ready is not Engaged.** Ready means source data is available. Viewer Walk's **Held** fallback uses a synthetic floor and can defer real wall attachment; only **Engaged** means real collision is attached. Walking resolves overlaps after integration; Fly uses a nine-ray approximate sweep. Neither guarantees that fast motion cannot cross thin geometry.

**`Physics.Raycast` does not hit SVO.** Use the package APIs. The base package does not load GLB or configure proxy MeshColliders, and it does not generate Rigidbody collision callbacks. Installing the optional backend does not make native Rigidbody objects automatically collide with SVO.

## Install

- **Git:** In **Window > Package Manager > + > Install package from git URL**, enter:

  ```text
  https://github.com/RuyeRuye/UnitySplatCollision.git
  ```

  The package is at the repository root; no `?path=` suffix is needed. Append `#<tag-or-commit>` to pin a published revision.
- **Embedded/local:** Copy the package to `Packages/SplatCollision/`, keeping `package.json` directly in that folder and preserving `.meta` files. For a checkout outside the project, choose **Install package from disk** and select its `package.json`.

The package ID is `io.github.ruyeruye.splat-collision`. It need not be discoverable in a UPM registry. Reference **SplatCollision.Core** and/or **SplatCollision.Unity** from business assemblies; do not reference Editor assemblies from runtime code. Version 0.3 changes component bindings: see [upgrade notes](CHANGELOG.md#upgrade-notes).

`SvoPlayerInput` supports **Input Manager (Old)**, **Input System Package (New)** and **Both**. New/Both needs the optional Input System package; Both reads only the new backend. With neither backend enabled there is no device input, but command injection remains usable. Unity 6000.3 skips absent name-based assembly references, so the optional `Unity.InputSystem` reference is not a mandatory dependency.

For a first run without external data, import [Basic Roaming](Samples~/BasicRoaming/README.md) from Package Manager.

## 0.4 sources and migration

Choose **Asset** (default for existing scenes), **URL** (HTTP/HTTPS), **Streaming Assets** (relative path) or **Local Path** (absolute native path, unavailable in Web players). The minimal setup below uses Asset. For external data skip import and enter the `.voxel.json` in **Voxel JSON Path** or **Voxel JSON URL**. The sibling BIN is inferred. Enter literal file names for Streaming Assets and escaped addresses for URLs. Query strings and fragments are preserved. Supply short-lived signed URLs through code to keep them out of serialized scenes.

Use **Load** to preview external files in Edit mode. Enable **Load On Enable** for runtime loading. Switching away from Asset clears its reference in one undoable edit and leaves the file intact. Expand **Status** for active and pending sources, packed bytes and elapsed time. Duration includes waits since the component call and excludes earlier Unity deserialization.

```csharp
source.ConfigureSource(SvoSourceKind.StreamingAssets, "Room/scene.voxel.json");
await source.LoadAsync(cancellationToken);
```

- Replace `LoadAsset(asset)` with `Load(asset)` and `SetData(data)` with `Load(data)`. Both return false on failure. Check LastLoadError. Explicit loads preserve the selected binding. To rebind, use `ConfigureSource(asset)` then `await source.LoadAsync()`. A changed binding unloads existing data. Use explicit loads to retain previous data on failure.
- Rename SvoCollider named arguments jsonLocation and binaryLocation to voxelJsonLocation and voxelBinaryLocation. Use `await source.LoadAsync(json, bin)` for independent locations. Handle faults and cancellation. SvoCollisionLoader names remain unchanged.
- CancelLoad restores the previous data. Unload drops the current instance and provider cache but keeps the binding. Other consumers and assets can still retain storage. An enabled unloaded or loading source remains registered. Exclude it with LayerMask or IgnoreOwner, or disable it to unregister. Included unavailable sources still report Unavailable.
- Failed can coexist with IsReady after a failed replacement. Use LastLoadError and MappingError to distinguish independent failures.

## Minimal setup

1. Export a matching `.voxel.json` / `.voxel.bin` pair; BIN has no self-describing header. See [export guidance](#export-collision-data) for orientation, units and suggested settings.
2. Select the JSON in Project and choose **Assets > Splat Collision > Create Source From Voxel JSON**. Its `.svocollision` manifest imports as a self-contained `SvoCollisionAsset`.
3. Add **SvoCollider** to an environment object, assign the asset and common scene **Root**. Enabled sources register automatically; no Manager GameObject is needed. The default mapping flips Z from Viewer Y-up/right-handed coordinates.
4. Add **SvoCharacterController / SvoCapsuleShape** for Walk or **SvoFlyController / SvoSphereShape** for Fly. Leave **Driven Transform** empty when the controller is on the actor’s rig. Otherwise assign the rig root that should move, not its child camera. The driven origin represents the motor eye, not the feet. Configure an optional **SvoMotionFrame** independently of the environment.
5. For screen picking and input, configure the actual Camera in **SvoClickNavigation** and **SvoPlayerInput**, or supply it when picking from screen coordinates. Keep one script responsible for writing the rig pose. To switch Walk/Fly, use **SvoRoamingController** with both modes driving the same rig and sharing one navigator.

Select the SvoCollider or its Root for Scene view occupancy; **Show When Unselected** keeps it visible. Shape wire previews work before initialization without issuing queries. Capsule dimensions are world lengths, independent of Transform scale; total height includes both caps. The Inspector reports invalid dimensions without changing them. Radius must be positive/finite, and total height finite and at least twice the radius (equality is valid).

## Runtime API

Examples below are method-body fragments using configured components and business-provided poses, rays and cancellation tokens. Include `using SplatCollision;` and `using UnityEngine;`. Choose the query domain first:

| Need | Entry point |
| --- | --- |
| One SVO source | `SvoCollider` or non-Mono `SvoCollisionInstance` |
| All registered environments | `SplatCollisionManager.Default.Context` |
| A destination in one selected SVO | `source.FindPlacementAsync(...)` with a reusable `SvoPlacementContext` |

### Source queries and controller commands

```csharp
await source.LoadAsync(jsonUri, cancellationToken: cancellationToken); // BIN inferred
if (source.Raycast(new Ray(origin, direction), out var hit, 100f, exitSolid: true))
{
    Vector3 normal = source.EstimateSurfaceNormal(hit.Point, direction);
}
walk.SetMoveInput(new Vector2(right, forward));
walk.AddLookDelta(new Vector2(lookRightDegrees, lookUpDegrees));
walk.SetJumpHeld(jumpHeld);
navigation.TryNavigate(new Ray(origin, direction));
walk.TryTeleport(new Pose(eyePosition, rotation));
walk.SetPaused(uiOpen);
```

Single-source `ResolveCapsule(center, totalHeight, radius, out push)` uses **total height**; Core `QueryCapsule` takes **inner-segment half-height**. Unity rays normalize direction, so maxDistance is a world distance. `OverlapsSphere/OverlapsCapsule` test strict geometric penetration (tangency is clear); `Check*` uses the iterative resolver's effective-correction threshold.

For custom scheduling, turn off `UpdateAutomatically`, inject input, then call `Tick(dt)`. Read Motor.Position (authoritative eye), DisplayPosition, Velocity, Grounded and Engagement separately. Core `SvoWalkInput.FromAxes` converts axes to frame deltas; direct MoveRight/MoveForward values are deltas, not m/s. Look deltas are consumed once; clear held input on disable/focus loss.

### Combined environment queries

Per-source SvoCollider / SvoCollisionInstance queries intentionally address one SVO. Use `SplatCollisionManager.Default.Context.BeginQuery()` for the registered combined environment; enabled SvoCollider sources and optional native backends register automatically. No manager GameObject or manual initialization is required. Do not retain the default service across Play sessions.

- CollisionRayRequest / CollisionShape use world-space double coordinates and distances. Scopes are synchronous: no await/yield, cross-frame hit tokens, registration changes or native-world mutation/simulation inside an operation. Invalidated/disposed/reused scopes and foreign hit tokens return Stale. Deferred normals require the original valid scope.
- Complete plus found=false is a complete miss. Unavailable, Unsupported, Stale, InvalidInput, BudgetExceeded and BufferTooSmall are failures/incompleteness, never a miss or proof of clearance.
- Strict overlap, positional correction and velocity contacts are different capabilities. Resolve needs final residual/tolerance evidence to report Converged; no push does not prove clearance. Tiny strict penetration can be within tolerance; Unknown cannot prove convergence. Accumulated correction is not a velocity-contact normal.
- Motion queries support spheres/capsules. Capsules must align with every relevant SVO source's Up. Multi-source solid-union ExitSolid is unsupported; containing hits are not fabricated surface normals.

### Unity conversions and convenient queries

With the SplatCollision namespace, use Vector3.ToSvoVector3(), SvoVector3.ToVector3(), Ray.ToCollisionRayRequest(), CollisionRayRequest.ToRay() and Bounds.ToCollisionBounds(). These copy components, not coordinate spaces, axes or units; ToVector3 reduces double precision. Use explicit mapping/frame transforms for world/local conversion.

```csharp
var context = SplatCollisionManager.Default.Context;
var status = context.Raycast(camera.ScreenPointToRay(screenPoint), out var hit, out bool found,
    maxDistance: 100); // One-shot: owns its scope and resolves normals by default.
if (status == CollisionQueryStatus.Complete && found)
{
    Vector3 point = hit.Point.ToVector3();
    Vector3 normal = hit.HasNormal ? hit.Normal.ToVector3() : Vector3.zero;
}

using var scope = context.BeginQuery(); // Multiple related operations share an explicit scope.
status = scope.Raycast(new Ray(origin, direction), out hit, out found, maxDistance: 100, needNormal: true);
var overlapStatus = scope.QuerySphere(origin, .2, out bool overlap);
var resolved = scope.ResolveCapsule(origin, Vector3.up, .2, .7);
```

Interpret hit/overlap outputs only on Complete; Resolve additionally requires Converged and residual evidence. Convenience APIs retain CollisionHit / Status rather than wrapping Unity RaycastHit. The one-shot scope is already disposed: its hit cannot request a deferred normal in a new scope.

Always use using or Dispose for BeginQuery. Omitting disposal loses lease-pool reuse; retained scopes also retain snapshots. This is not necessarily a permanent native leak, but GC is not an operation-lifetime policy. Scope copies share one lease: disposing one invalidates all copies. IsValid does not detect every forbidden cross-frame use. BeginQuery() and an omitted convenience filter mean CollisionFilter.All; default(CollisionFilter) / new CollisionFilter() have a zero mask, not All.

### Motion controllers and shapes

`Configure(SvoMotionFrame frame = null, Transform drivenTransform = null)` binds coordinates and the object to move, not collision geometry. `DrivenTransform` is the effective target: the assigned Transform or, when empty, the component host. The controller never searches for a Camera. If an assigned target is destroyed during Play, motion fails rather than moving the host; explicitly assign another target or clear the binding to recover.

No frame means world space with the Viewer Z reflection. Only Reset infers a parent frame; explicit clearing does not refill it. A real binding change starts from the current pose of the selected target and invalidates old input, spawn and navigation. Moving the same frame anchor carries the actor; losing an assigned frame during Play is not a world-space fallback.

Walk requires a capsule for its eye offset, ground probes and Held/Engaged logic. Fly requires a sphere for its approximate sweep. Shapes do not register environment geometry or automatically form compounds. `SvoMotionShape` / `CollisionShape` express only spheres/capsules: adding a Box subclass alone cannot add box collision. Custom locomotion may reuse supported queries; other geometries require changes to the numerical contract, relevant backends and motion algorithm.

Capsules must align with every relevant SVO source's Up. A sloping floor does not imply tilted motion Up. Rotating Frame and SVO together can preserve compatibility; tilting only Frame against an upright SVO returns Unsupported. Fly spheres do not have this axis restriction. Shape previews use the actual numerical pose: mapped Up and eye-to-center offset for Walk, displayed body center for Body.

### Self exclusion and hit identity

Walk/Fly movement and click picking both pass **`DrivenTransform.gameObject`** as the query owner. Neither the navigator nor the motion/environment frame defines that owner. A detached Controller host is not automatically excluded. SplatBody, which moves its own Transform, declares its own GameObject.

Each backend interprets that identity. The Unity Physics Extension excludes Colliders on the owner and descendants; parent Colliders remain candidates. Put self Colliders on or below the driven object if they should be excluded. SVO uses source-component reference identity, not GameObject hierarchy matching; its `hit.Feature` remains the actual `SvoCollider`.

```csharp
using var scope = SplatCollisionManager.Default.Context.BeginQuery();
var status = scope.Raycast(request, out var hit, out bool found);
if (status == CollisionQueryStatus.Complete && found &&
    hit.Feature is SvoCollider source && source.TryGetInstance(out var instance))
{
    Vector3 sourceUp = instance.Mapping.WorldUp;
}
```

`request` is a valid world-space `CollisionRayRequest`. Native hits carry the actual Unity `Collider`; custom providers may use other Feature identities. The current source instance is not a retained hit snapshot. Resolve deferred normals only in the original valid scope. For motion/teleport Up, use `controller.TryCaptureMotionFrame(out var mapping, out var error)` and `mapping.WorldUp`, not a nearest source. There is no nearest-source discovery API; keep an explicitly selected SVO for Placement or use actual hit provenance.

Default-service/Context access is main-thread-bound. Do not cache the service across Play sessions or use retained Context references to bypass that restriction. Engine-free code is not a promise of concurrent access.

### Input injection and UI

SvoPlayerInput accepts a MonoBehaviour implementing ISvoRoamingController. When Roaming is assigned, its ActiveController is the sole target; input is never broadcast to all enabled controllers. Device/pointer handling is separate from movement interpretation. Default Walk/Fly handlers implement planar movement/jump versus spatial movement and their speed modifiers. Register a custom ISvoPlayerInputHandler through this adapter's RegisterHandler<T>(factory): exact runtime type matching, no reflection scanning or implicit base-type resolution. The factory runs once per binding; handlers inject commands, never poll devices or tick motors. Switching, pause, focus loss and disable clear the old handler. Missing handlers report LastError rather than silently providing only mouse look.

```csharp
// Business-defined types; registration affects this input adapter only.
input.RegisterHandler<MyController>(target => new MyPlayerInputHandler(target));
input.Configure(myController, navigation, viewCamera);
```

Input flows from device/business/AI adapter to Controller, then Motor; controllers do not look up an input component. Use SetMoveInput (Walk Vector2 / Fly Vector3), AddLookDelta, Walk SetJumpHeld and SetInputSpeedMultiplier. Look deltas are consumed once; clear held input on disable/focus loss. Adapters inject before controller updates; with manual scheduling, inject first, then Tick. Do not run two manual-input adapters without an explicit arbitration policy.

- **New Input System:** SvoPlayerInput polls Keyboard/Mouse when the package and ENABLE_INPUT_SYSTEM are present. Both mode chooses this backend once, not both APIs, even if a device is absent.
- **Old Input Manager:** the same SvoPlayerInput uses UnityEngine.Input when only ENABLE_LEGACY_INPUT_MANAGER is active. Keys are read directly; mouse look uses standard Mouse X / Mouse Y axes (default sensitivity .1). Customized axis sensitivities affect look speed. No new Input System package is needed. Both backends share Browse/FirstPerson, click/drag, focus, cursor and UI handling.
- **Target navigation:** SvoPlayerInput dispatches through ISvoNavigation; SvoRoamingController.ActiveNavigation exposes the active target navigator. SvoClickNavigation owns picking, anchoring, markers and cancellation; the bound ISvoNavigationController supplies its mode-specific ISvoNavigationSteering. This is straight-line steering, not pathfinding.
- **Web:** uses the same Unity input APIs as desktop; there is no custom native/JavaScript input bridge. The only Web-specific input setting is Unity WebGLInput.stickyCursorLock for cursor-lock behavior. Browser focus, pointer-lock restrictions and Escape still require a Web Player check.

Browse defaults to free cursor, drag-to-look, short-click navigation, WASD/arrows, Space jump, Q/E flight descent/ascent and Shift/Ctrl speed. On touchscreens, one finger drags to look or taps to navigate in Browse; FirstPerson is still the desktop mouse-lock mode, with Esc to return to Browse. Bind `IsPointerBlockedAt(screenPosition)` to prevent touches and clicks on UI from reaching the scene (`IsPointerBlocked` still supports existing mouse-only callers). Use `SetUiMode` / `ResumeNavigation` for modal pauses. There is no uGUI dependency. Web templates must not independently force pointer locking on a Browse entry button.

Attach application controls with `SetMovementSource(ISvoPlayerInputSource)`; pass `null` to detach them. Return `true` from `TryReadMovement` to replace that frame's keyboard movement state, or `false` to fall back to the keyboard. Use `SvoPlayerInputState` for movement, jump, speed or flight lift; camera gestures still go through the built-in adapter. `ResetInput` must drop held controls and queued presses so that focus loss, UI suspension or controller changes cannot replay old input.

### Navigation, modes and spawn

`SvoRoamingController.Mode` reports the **applied** mode. `TrySetMode` and Play-mode Inspector changes share the transition; Inspector requests reconcile before the input adapter's Update. Switching hands off one driven rig. Different Controller hosts are allowed, but both modes must resolve to the same driven Transform. A successful switch cancels the old target, clears motion, and preserves pause. A mismatch or failed preparation leaves the applied mode, pose and navigation unchanged. Repeating an already applied mode is idempotent. Look remains mapped yaw/pitch, not a free-roll camera.

`ActiveController` (`ISvoRoamingController`) and `ActiveNavigation` (`ISvoNavigation`) provide common lifecycle access; the different Walk/Fly motors and movement axes remain concrete. The coordinator can fill missing local controller and navigator references. Configure the view camera in the input/navigation adapters, not on the motion controller. Motion shapes are never compounded.

Click speed is `target business multiplier × controller SpeedMultiplier × live input modifier`, applied once before target movement generation. Shift/Ctrl affect an ongoing click target rather than freezing their value on click. Modifier-only changes retain turning/braking state. Fly acceleration/deceleration and FOV standoff are not scaled as arbitrary displacement.

```csharp
roaming.TrySetMode(SvoRoamingMode.Fly);
roaming.ActiveNavigation?.TryNavigateTo(worldPoint, worldNormal);
roaming.CaptureSpawn(); // optional explicit replacement after initialization
bool restored = roaming.TryResetToSpawn(); // precise, no automatic relocation
// roaming.TryResetToSpawn(adjustPosition: true); // explicitly request local spawn adjustment
```

The shared initial spawn is motion-frame-relative canonical position/yaw/pitch, world-relative without a frame. POI teleports, mode switches and data revisions do not overwrite it; the explicit motion Root carries it. Replacing geometry does not invalidate it. Rebinding the effective driven object or motion frame makes the old spawn unavailable; the new binding captures its own spawn. Reset recomputes engagement instead of restoring old velocity, jump latch, last-clear or synthetic floor; UI pause is preserved. Standalone controllers expose the same spawn operations. `TryInitialize()` enters ready data without advancing time, including while paused.

```csharp
navigation.Configure(walk, viewCamera);
roaming.Configure(walk, fly, navigation);
roaming.ActiveNavigation?.TryNavigateTo(worldPoint, worldNormal);
```

SvoClickNavigation owns picking, anchoring, markers and cancellation. Its bound ISvoNavigationController supplies an ISvoNavigationSteering; custom MonoBehaviour controllers can implement these contracts without inheriting Walk/Fly. A picked target follows its hit source/revision; TryNavigateTo(point, normal) is world-space, with a four-argument overload for an explicit Transform anchor. Rejected picks do not replace an active business target. Native containing-origin picks remain unsupported when they require ExitSolid; self exclusion does not skip arbitrary containing solids.

MarkerStyle controls visibility, color/alpha, world radius/width and surface offset. Runtime edits apply on the next active draw; invalid values hide the ring. Segment count and internal budgets are not public tuning.

## Body and optional native physics

### SplatBody

SplatBodyMotor / SplatBody provide linear gravity, velocity, environment blocking/sliding, kinematic MovePosition, teleport and optional interpolation. Explicitly select one sphere/capsule Shape; no Sphere is required or added. Creation/Reset fills only an unambiguous local shape. Multiple shapes require explicit binding; missing geometry makes Tick return InvalidInput. Per-contact constraints are required; correction-only providers cannot enable body integration. There is no body pairing, mass/angular dynamics, stacking guarantee, joint/friction/restitution model or Rigidbody callback.

MovePosition requires kinematic mode and is consumed next fixed step without gravity; teleport resets velocity/interpolation. Failed steps retain committed position and invalidate transient state. A failed teleport, including invalid coordinates or an unavailable environment, also clears queued MovePosition, velocity and interpolation tracking without moving the Transform or issuing cleanup queries; inspect LastQueryStatus. FixedUpdate advances automatically: do not also call Tick manually. Integration is bounded/discrete, not exact CCD; internal limits are not public tuning. See [implementation limits](ThirdParty/PORTING.md#query-completeness-and-implementation-limits).

```csharp
var shape = actor.AddComponent<SvoSphereShape>();
var body = actor.AddComponent<SplatBody>();
body.Configure(shape);
body.IsKinematic = true;
body.MovePosition(nextWorldPosition); // Consumed by the next automatic FixedUpdate.
```

### Optional Unity Physics Extension

Install the separate `io.github.ruyeruye.splat-collision.unity-physics` package (Unity Physics module required). Extension 0.3.0 declares base 0.3.0 and also works with base 0.4.0. The packages are versioned independently. Enable one `SplatUnityPhysicsBackend` per participating PhysicsScene. Ordinary additive scenes share the default PhysicsScene, so collectively need only one backend. The base package does not reference this assembly or PhysicsModule. See the extension's own README for installation, supported primitive/convex Colliders, filtering, synchronization, query proxies and precision limits. No independent extension download URL is assumed here.

## Coordinates and export

### Coordinate mapping

`WorldFromRaw = Root × Calibration × AxisMap × VersionCorrection`.

Missing/1.0 versions require raw X/Y negation; 1.1 does not. This is applied once by the Core query contract. Explicit axes can include a reflection; the Root's full ancestor matrix must be affine, orthogonal, positive uniform scale, with no shear or accidental reflection. Custom axes use each output axis exactly once. A previously bound environment Root that is destroyed or cleared makes source queries fail rather than silently switching coordinates. To intentionally use world space, call `source.ConfigureRoot(null)` or use **Use world space Root** in the SvoCollider Inspector. This is separate from clearing the controller’s Motion Frame.

Unity API radii, heights and distances use world units. Capsules align with the mapped data Up, not necessarily global Y. `SvoCollisionInstance` accepts a world-from-**canonical** matrix: do not also apply the metadata version correction to it. Source Root motion moves geometry only. Explicit Motion Frame motion carries actor/spawn state; uniform scale changes recompute canonical dimensions. Business targets default to world space, with an explicit Transform anchor overload. Picked targets retain only the hit source identity. Reflected matrices are not converted directly into Quaternions; camera rotation is rebuilt from semantic forward/up.

### Export collision data

Before importing into Unity, export the Gaussian model to SVO collision data with [splat-transform](https://github.com/playcanvas/splat-transform). See the official [collision generation guide](https://developer.playcanvas.com/user-manual/splat-transform/collision/) and [voxel format](https://developer.playcanvas.com/user-manual/splat-transform/voxel-format/). A `.voxel.json` output name also produces its matching `.voxel.bin`. This package needs only that pair; `--collision-mesh` and its `.collision.glb` output are not required. Check `splat-transform --help` for the options supported by the installed version.

#### Orientation, units and seed

**Align the model before filling or carving.** Its semantic up direction must point along processing-space **+Y**. Floor filling uses Y as vertical and XZ as horizontal; the carving body is also Y-aligned. The tool does not infer gravity. Bake the orientation in an authoring tool or correct the input with splat-transform's `--rotate`. Rotating the Unity Root afterward cannot repair fill operations performed along the wrong axis. Keep the rendering model and collision export transforms consistent with their Unity mappings.

The recommendations below assume **one data unit equals one meter**. Scale the input or convert all lengths otherwise. `--seed-pos x,y,z` uses the processed model's coordinates. Place it in clear space inside the intended walkable region. For carving it represents a body-center location, not feet or camera-eye position: start about half the carving height above the floor, allowing clearance for voxel rounding. Use the middle of a room indoors, or the body center above a valid standing location outdoors. Avoid walls, below-floor points and out-of-grid positions; check export logs for blocked/outside seed warnings.

#### Suggested starting points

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

### Required and preferred destination space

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

## Loading and memory ownership

Call async Unity APIs on the main thread. Native file paths use file IO; HTTP, Web and Android StreamingAssets use UnityWebRequest. Players cannot read arbitrary Editor Assets paths. Remote Web JSON/BIN both need CORS. LoadFile(path) / LoadAsync(url) infer .voxel.bin while preserving URL query/fragment; supply binaryLocation explicitly for other naming.

New requests supersede old ones; unload/disable/destroy cancels pending work. Handle exceptions and cancellation. Components pause queries/movement during Loading; only a fully validated replacement commits. Failed replacement retains the prior data and reports Failed/LastError. Metadata, packed lengths, EOF, references, tree structure and version are validated.

### Packed-data ownership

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

### Source manifests and Player assets

Source manifests store both source asset GUIDs. Edit the single importer binding panel and use Unity **Apply/Revert**; the asset panel only displays packed-data statistics. Editing does not immediately rewrite the manifest:

```json
{ "metadataGuid": "<JSON asset GUID>", "binaryGuid": "<BIN asset GUID>",
  "metadataHint": "scene.voxel.json", "binaryHint": "scene.voxel.bin" }
```

GUIDs are authoritative; hints never act as fallback references. Moving/renaming either source preserves its identity. Deleting/recreating the same filename with a different GUID requires rebinding. Filename-based manifests are not supported; recreate or rebind them using GUID-based source references.

Package source files use their resolved physical paths. Git/registry packages are read-only: create an editable source manifest under Assets rather than modifying Library/PackageCache. Invalid bindings or write failures leave the draft unapplied; Revert restores saved bindings.

The imported SO serializes **complete metadata and packed bytes**. A built Player referencing it does not need original files or StreamingAssets. Clean Editor reimport still needs the original source assets; a cached import is not a backup. Ordinary JSON/BIN importers are untouched.

The packed asset has no serialized JSON/BIN Object references. GUID import dependencies alone do not pack the originals into a Player. Resources/StreamingAssets/Addressables, separate source references or multiple self-contained assets can still duplicate payloads; this is not global deduplication.

## Architecture and development

- **SplatCollision.Core** has no engine references. Runtime/Logic contains Core (upstream-aligned SVO/Viewer algorithms), Placement (single-SVO searches) and Composition (provider registration and query coordination), all in one assembly.
- **SplatCollision.Unity**, parallel under Runtime/Unity, provides automatic source registration, the object-free default service, motion frames/shapes, controllers, SplatBody and loading. Input System support is optional. **SplatCollision.Editor** isolates importers, inspectors and Scene view preview; the optional **Unity Physics Extension** remains a separate package.
- Dependency direction: Core does not depend on Placement/Composition; Placement may use Core, not Composition lifecycle. Composition may use Core and, when needed, Placement. Unity adapts these layers, never the reverse.

### Direct Core API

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

### Movement defaults and entry policy

AdjustSpawn defaults true for first entry and dimension/unit reconfiguration. Composition performs bounded local correction; Walk first tries a motion-down floor ray. Ordinary geometry replacement, recovery and pause do not automatically relocate a committed pose. TryTeleport(pose, false) skips adjustment. Configure/Attach/Enter, initialization and the complete operation share one query scope; failure retains the committed eye and discards candidate state without further queries.

Walk uses fixed 1/60 s steps with at most 10 substeps, accumulated input, interpolated display pose, five ground probes and a spring/damper. Defaults are 1.5 m total height, .2 m radius, 1.3 m eye height, 4 m/s jump speed and 9.8 m/s² gravity. Jumping requires release before retriggering. Hover Height defaults to 0.2 m. Increasing it can reduce camera shake on stairs and uneven voxels, raising both the capsule and the eye. Set it to zero for ground contact. If composed collision correction stalls during a walk step, the motor rolls back that step and keeps the new view angles. The controller revalidates the retained pose. Walk targets arrive within .5 m and stop if progress stays below .6 m/s for .2 s.

Fly has a .2 m camera sphere, full forward/right/up basis, no gravity and frame-driven motion. `SvoSphereMover` ports the nine-ray approximate sweep, .001 m skin, three slide iterations, sphere resolve and last-clear fallback. **This is not exact sphere CCD.** The unchanged Core retains its single-provider voxel-shell search; composed Unity controllers use the explicit composition entry policy instead. No shared voxel resolution is invented. Held is not proof of clearance; incomplete or unsupported queries abort instead of becoming clear space.

`SvoFlySource` provides three-dimensional turning, acceleration/braking, .75–4 m FOV-dependent standoff and .25 m/s-for-.5 s blocked cancellation, without pathfinding. WASD/QE flight has .992/.993 keyboard acceleration/deceleration smoothing and Shift x4/Ctrl x.25. Walk retains fixed-step integration and x2/x.5 modifiers.

### Performance and preview contracts

Queries capture one readonly packed reader, cache local terminal/leaf regions, and skip uniform-region occupancy lookups. Ray traversal deliberately keeps scalar boundary additions to preserve floating-point grouping, Z/Y/X tie order and raw exit-cell identities; it does not multiply-step across boundaries. Resolver candidate order and solver tolerances remain unchanged. Hot query paths use local readers and value types without per-query managed scratch buffers.

Mapping caches compare actual Root identity/matrix, mapping identity and every mutable field, not frameCount or Transform.hasChanged. Inverses, raw matrices and bounds are reused, including same-frame changes and recovery from invalid mappings.

Editor GPU word buffers are shared per Data reference. Output textures/cache keys remain separate per source/SceneView/mapping. Uploads use a reusable 64 KiB chunk, not another full uint payload. Static views reuse dispatch results; closed views, hidden/removed sources and reload release resources. Counters report resource/submission counts, **not GPU execution time**. Full visualization remains Editor-only; non-compute fallback is a bounded local wire preview.

Test assemblies are conditional on Unity Test Framework being installed. The package itself does not require NUnit or Input System. Benchmark results depend on the platform and workload; see the consuming project's validation record for executed measurements and coverage.

### Validation and reproduction

The pinned fixture exercises 200 rays, 100 sphere/capsule queries, 360 mixed-rate walk frames and 40 navigation frames at 1e-8 tolerance. Run the existing fixture from the package directory:

```sh
dotnet run --project Tools~/CoreChecks/CoreChecks.csproj -- Tests/Fixtures/upstream-1.43.3.json
```

Tools~/IsolationChecks compiles Core, Unity and the sample runtime without renderer, geography, physics or host-project references. The no-input configuration uses three engine modules; input/Web variants add the relevant input and WebGL modules and optionally Unity.InputSystem. Tools~/PlayerSmoke documents the native/Web real-data smoke harness and its localhost-only browser runner. Tools~ is not imported by Unity.

The fixture covers numerical behavior, not platform integration. Unity lifecycle tests, engine-only compilation checks and the native/Web smoke harness provide separate coverage. The fixture has no Fly frame sequence. Executed test counts, platform versions, measurements and untested scenarios are recorded in the consuming project's validation documentation.

Regenerating the fixture is a separate upstream-maintenance action: `node Tools~/Reference/generate.mjs <local-supersplat-viewer> Tests/Fixtures/upstream-1.43.3.json`. It executes unmodified pinned TypeScript with a minimal PlayCanvas value-math shim and rejects a different commit; normal checks do not regenerate it.

See [CoreChecks](Tools~/CoreChecks/README.md), [InputChecks](Tools~/InputChecks/README.md) and [PlayerSmoke](Tools~/PlayerSmoke/README.md). Source-layer checks use Tools~/CompositionChecks with SourceLayer=CoreOnly/Placement/All. Tools~/AllocationChecks covers calibrated .NET scope/ray/resolve allocations, not Unity/native allocations. Unity Test Framework enables the conditional package EditMode/PlayMode assemblies; it is not a runtime dependency.
