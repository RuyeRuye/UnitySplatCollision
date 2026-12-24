# Changelog

## 0.4.0 - 2026-12-24

### Breaking changes

- Replace `SvoCollider.LoadAsset(asset)` with `Load(asset)`. Explicit loads leave the Inspector binding unchanged. Use `ConfigureSource(asset)` followed by `await LoadAsync()` to bind and load.
- Replace `SetData(data)` with `Load(data)`. Check its boolean result and `LastLoadError` for failure. Use `Unload()` to drop data. Neither removed method has an obsolete alias.
- Rename the collider's named location arguments to `voxelJsonLocation` and `voxelBinaryLocation`. Use `LoadAsync(cancellationToken: token)` for a configured load. The lower-level loader retains its parameter names.

### Added

- Select Asset, URL, Streaming Assets or Local Path. A manual preview reads external pairs in Edit mode. Changing away from Asset clears its reference in the same Undo operation.
- Configure sources independently of explicit loads. Inspect pending and active sources, elapsed time, packed size and separate load and mapping errors. Cancel a replacement without discarding committed data.

### Fixed

- Release cached Unity provider references on unload and successful replacement. Preserve layer and owner filtering for unavailable sources.
- Notify observers on synchronous failures and preserve the load error across coordinate recovery. Handle literal file-name fragments when inferring native BIN paths.
- Existing scenes default to Asset. No Core, upstream fixture, on-disk data or algorithm changes.

## 0.3.2 - 2026-12-18

- Expose `SvoCharacterController.HoverHeight` in the Inspector and at runtime. Keep the upstream 0.2 m default to reduce camera shake on stairs and uneven ground. Lower values bring the capsule and eye closer to the ground.
- Roll back blocked walk steps when composite collision correction stalls. Keep view rotation responsive and revalidate the retained pose before applying it.
- Preserve heading when re-entering a vertical view and prevent Walk and Fly from flipping during a full pitch sweep.

## 0.3.1 - 2026-12-07

- Add single-finger tap navigation and drag-to-look in Browse for both new and legacy input backends, without mouse lock.
- Add an optional `ISvoPlayerInputSource` for host controls and a screen-position UI hit test. The Basic Roaming toolbar uses the hit test for mouse and touch; the package does not add a dependency on uGUI or ship a joystick.

## 0.3.0 - 2026-12-03

### Breaking changes

- SplatBody no longer requires/adds a Sphere. Assign one shape explicitly; only a unique local shape is inferred on creation/Reset.
- SvoPlayerInput replaces concrete character/fly fields with one generic controller target; Roaming remains the active-target selector. Register custom per-target handlers through RegisterHandler<T>.

- Replace SvoClickToMove / SvoClickToFly with one SvoClickNavigation. Bind a MonoBehaviour implementing ISvoNavigationController; Walk/Fly supply ISvoNavigationSteering strategies. Roaming.Configure now accepts one shared navigator. Rebind existing serialized navigation fields; no compatibility components remain.

- Replace controller CollisionSource / Configure(SvoCollider, ...) with independent SvoMotionFrame / Configure(frame, drivenTransform) and explicit motion shapes. Spawn follows the motion frame (world space without one), not a representative collision source. No Legacy path or compatibility overloads.
- Rename `EyeTransform` to `DrivenTransform`. The optional output defaults to the component host; controllers no longer search for child cameras. `Configure` uses the named parameter `drivenTransform`.
- Stage the destination before switching Walk/Fly; an unavailable mode or a different driven object rejects the switch and retains the previous mode, pose and navigation.

### Added

- Unity component conversions and world Ray/Sphere/Capsule query conveniences, including an internally scoped one-shot ray query. Preserve numerical hit/status contracts; no parallel wrapper hierarchy.
- Public query XML contracts for world units, constructor parameters, completeness, normals and mandatory pooled-scope disposal; explicit zero-filter versus All guidance.
- Explicit Motion Frame/motion-anchor clearing and rebinding recovery, old spawn/input/target invalidation, and tilted-frame regressions. Empty or Editor-null motion references use world-based coordinates without serialized binding-history flags. Environment SvoCollider Roots retain their separate explicit world-space rebind rule.

- New and legacy input in the same SvoPlayerInput: Both prefers the new backend once. Shared cursor/focus/UI state and command injection; old mode requires no Input System package. Add backend-selection/mapping tests and real-module compilation variants.
- Shape-owned sphere/capsule wire geometry with query-free Editor pose adapters for Walk/Fly/Body, including mapped Up and eye-to-body offset before initialization.

- Multi-provider environment queries: automatic SVO registration, object-free lazy SplatCollisionManager, scoped snapshots, filtering, explicit completion/capability states, source-bound deferred normals and residual/tolerance evidence.
- SvoCapsuleShape / SvoSphereShape for built-in Walk/Fly; SplatBodyMotor / SplatBody for limited linear gravity, contact-constrained sliding and kinematic movement. No full Rigidbody or body-pair dynamics.
- Separate optional Unity Physics Extension with selected-PhysicsScene queries against supported primitive/convex colliders.
- Provider/residual, body, directory dependency, lifecycle and native-backend tests; standalone numerical/allocation and no-PhysX compilation checks.

### Fixed

- Walk/Fly and click picking use the effective driven GameObject as owner. The optional native backend excludes that object and descendants, not its ancestors or a detached Controller host. SVO source/hit identity is unchanged.
- Failed Body teleports clear queued kinematic movement, velocity and interpolation tracking for invalid coordinates, unavailable environments and query failure, without moving the committed pose or issuing cleanup queries.
- Capsule Inspector reports invalid radius/total height without clamping; equality at the diameter is valid. Runtime rejection remains in place.

### Changed and retained

- Runtime/Logic and Runtime/Unity are parallel assembly folders. Core, Placement and Composition share the engine-free SplatCollision.Core assembly; SplatBody belongs to SplatCollision.Unity. Algorithm contents, packed assets and moved-file GUIDs are preserved.
- Controller initialization, Tick, teleport, reset and mode entry use complete operation scopes; failure cleanup does not issue more queries. Reuse Context within an operation while retaining thread protection.
- Walk remains Viewer-style Held/Engaged roaming, not a standard KCC. No exact CCD, multi-source union exit, pathfinding or arbitrary-shape motor is added. Per-source Placement remains separate from combined movement.
- Reorganize bilingual base/extension READMEs around installation, minimal use and runtime contracts, followed by physics, coordinates, Placement, loading and developer checks. Update sample bindings and package-relative tool commands; implementation details remain in PORTING.

### Upgrade notes

- Keep SvoCollider assets/Roots on environment objects. Remove controller CollisionSource bindings; configure an optional SvoMotionFrame independently. Add/rebind SvoCapsuleShape for existing Walk components and SvoSphereShape for Fly; set eye height on Walk and dimensions on the shape.
- Serialized `eyeTransform` references migrate to `Driven Transform`. If the old reference was a child Camera but the whole rig should move, assign the rig root instead. Keep the Camera assignment in input/navigation. Rename programmatic `EyeTransform` access, custom interface implementations and `eye:` named arguments.
- Existing spawn coordinates must be captured for the intended driven object and motion frame. Business targets default to world space; explicit/picked anchors retain their source identity. Removed navigation components and their bindings still require manual migration.
- Reference SplatCollision.Core and/or SplatCollision.Unity. Remove provisional 0.3 work-in-progress Composition/Dynamics/SimpleBody assembly references if present; Body types are SplatBodyMotor / SplatBody in Unity, with no aliases. See the [runtime API](README.md#runtime-api) for current usage and capability boundaries.

## 0.2.0 - 2026-11-26

### Breaking changes

- Move SvoPlayerInput into SplatCollision.Unity; remove consumer references to SplatCollision.InputSystem. Input remains conditional on the package and active input backend.

- Rename Core types: `SvoQueries` → `SvoVoxelCollision`, `SvoCharacterMotor` → `SvoWalkMotor`, `SvoWalkTarget` / `SvoFlyTarget` → `SvoWalkSource` / `SvoFlySource`, and `SvoMotorInput` → `SvoWalkInput`. No compatibility aliases are provided.
- Rename Core collision methods to `QueryRay`, `QuerySphere`, `QueryCapsule` and `QuerySurfaceNormal`, and motor `Tick` to `Update`. Unity world-space query methods and controller `Tick` remain available.
- Use GUID-based JSON/BIN source manifests. Filename-based manifests require recreation or rebinding; no automatic migration is provided.

### Added

- Explicit copy, ownership-transfer and array-backed borrow APIs; direct synchronous NativeArray and NativeArray.ReadOnly input.
- Layered surface, ground, standable and local-connectivity queries with reusable contexts, cancellation and stale-data detection.
- Required/preferred cylinder and foot-relative box destination-space constraints, including volume and support checks.
- Optional spawn adjustment, operation-specific teleport adjustment and source-relative spawn capture/reset.
- Collision-aware Fly motor and target input, Walk/Fly coordination and common controller/navigation interfaces.
- Live click-navigation speed modifiers and configurable target markers.
- `SvoVector3.Cross`.
- Deterministic API/trace capture, navigation/mover regressions and Player HTTP failure/cancellation checks. Test assemblies are conditional on Unity Test Framework.

### Changed

- Reuse one reader per placement Step, named readonly candidate/offset arrays, and little-endian word views with a big-endian fallback.
- Resolve package files through UPM physical paths and protect Git/registry package manifests from writes.

- Separate Core contracts, shape/normal/ground partials, sphere spawn search and shared navigation/progress helpers by responsibility.
- Consolidate importer bindings into one staged Apply/Revert panel; the runtime asset inspector displays statistics only.
- Use exact-buffer file loading, native chunked HTTP receive handling and incremental bitset validation with metadata/payload size limits. Web uses DownloadHandlerBuffer.
- Cache packed readers, uniform occupancy regions and exact-input coordinate mappings.
- Share Editor GPU word storage and reuse bounded uploads, per-source/view dispatch caches and target-ring buffers.
- Separate requested and applied movement modes; reconcile Inspector/API changes through the same idempotent, pose-preserving transition.

### Fixed

- Preserve importer drafts on invalid bindings/write failure; retain staging with missing imported assets and refresh both fields on Revert.
- Route input/reset/cancellation through the active remote coordinator and release only owned cursor locks.
- Invalidate sphere-mover fallback when the collision reference changes.
- Clear stale placement candidates and avoid mapping absent candidates.
- Count connectivity transitions once, independently of neighbor-work budgets.

- Clear the previous controller's queued navigation input when rebinding click navigation.
- Apply controller, target and live input speed multipliers once while preserving target turning and braking state.
- Preserve shared spawn across POI teleports, mode switches, data revisions and Root transforms.
- Fill only missing local component references without replacing explicit assignments.
- Retain narrow-door connectivity when additional destination-space constraints require an open arrival area.

## 0.1.0

- Initial SuperSplat Viewer 1.43.3 SVO queries, character motor, and target navigation port.
- Unity world-space APIs, explicit root/axis/unit mapping, asynchronous loaders, and components.
- Optional Input System browse/first-person input and project-independent target marker.
- Dedicated source importer, UI Toolkit inspectors, and compute-based SceneView overlay.
- Pinned upstream golden fixtures, contract/lifecycle tests, and synthetic roaming sample.
