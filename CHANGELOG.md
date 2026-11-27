# Changelog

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
