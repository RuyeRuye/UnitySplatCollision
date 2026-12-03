# Porting architecture

Reference: SuperSplat Viewer **1.43.3**, commit `453059cefd395e51444188a9909df0b617e3b819`.
License and attribution: [SuperSplatViewer-LICENSE.txt](SuperSplatViewer-LICENSE.txt) and [NOTICE.md](NOTICE.md).

## Design principles

The Core implementation follows the upstream domain vocabulary, module responsibilities, algorithm stages and call flow. C# naming and type conventions apply: PascalCase members, I-prefixed interfaces, double-precision value vectors, bool/out query results and readonly memory views. Exceptions represent invalid input; cancellation tokens control asynchronous operations.

The SplatCollision.Core assembly contains three logical directories: Core for packed data, upstream-aligned collision/motor/navigation algorithms and low-level adaptations; Placement for the package single-SVO searches; Composition for provider/query coordination. These are not separate assemblies. These runtime algorithms execute on the CPU without Compute Shader queries or GPU readback. Unity provides world-space mapping, transport, assets, component lifecycle, input adapters and presentation. Motors operate on numerical poses rather than engine camera objects. Navigation sources generate movement input; they do not load collision data or move a Transform directly.

Core `QueryCapsule` takes the **inner-segment half-height**. Unity `SvoCollider` and `SvoCollisionInstance` provide world-space convenience methods such as `Raycast` and `ResolveCapsule`; the latter takes **total capsule height**. These interfaces serve different coordinate and type boundaries.

## Module and method map

Paths below are relative to Runtime/Logic/Core unless marked Unity.

| Upstream | C# counterpart | Adaptation |
| --- | --- | --- |
| `collision/collision.ts`: Collision, RayHit, PushOut | ISvoCollision.cs, SvoRayHit.cs, SvoVector3.cs | QueryRay / QuerySphere / QueryCapsule / QuerySurfaceNormal; vectors and bool/out replace scalar lists, nullable objects and scratch results |
| `collision.ts`: resolveIterative | SvoVoxelCollision.Shapes.cs: ResolveIterative | Four passes, normal projection, accumulation and push threshold; local value normals avoid delegates/closures and shared scratch |
| `voxel-collision.ts`: metadata, arrays/loading | SvoMetadata, SvoCollisionData, SvoValidation; Unity SvoJson/SvoCollisionLoader | Validated metadata and one packed backing; explicit copy/own/borrow; IO belongs to Unity |
| `VoxelCollision.queryRay` | SvoVoxelCollision.cs: QueryRay → QueryRayRaw | Legacy correction, slab intersection, DDA, first hit/solid exit; cached local reader |
| `querySphere/queryCapsule`, deepest penetration | SvoVoxelCollision.Shapes.cs: QuerySphere / QueryCapsule → ResolveIterative → ResolveDeepestPenetrationCapsule | Sphere uses zero capsule segment; radial/inside-face handling and strict candidate order retained |
| `isVoxelSolid/checkLeafByIndex` | SvoCollisionData.IsRawVoxelSolid, SvoTreeReader | Sentinel, child rank and mixed masks; ref-struct cache and uniform occupancy skips |
| `querySurfaceNormal/scoreSurfaceCandidate` | SvoVoxelCollision.SurfaceNormal.cs: QuerySurfaceNormal / ScoreSurfaceCandidate | Nine candidates, three depth layers, exposed-face scores; reader passed by ref |
| `walk-controller.ts` | SvoWalkMotor.cs + SvoWalkMotor.Ground.cs | Numerical Update/Enter/Attach/ResetMotion; Unity SvoCharacterController owns the eye Transform |
| `_step/_checkCollision` | Step → CheckCollision | Reengagement, support, jump, spring/gravity, planar movement/damping, integration, then capsule correction |
| `_capsuleClear/_floorBelow/_canEngage/_standOnFloor/_tryStandFrom/_fit/_hold/_probeGround` | CapsuleClear / FloorBelow / CanEngage / StandOnFloor / TryStandFrom / Fit / Hold / ProbeGround | One motor owns ground/entry state; no additional ground-service object |
| `fly-controller.ts` | SvoFlyMotor.cs | Attach/Enter/Update and camera basis; SphereMover handles collision; Unity SvoFlyController owns lifecycle |
| `collision/find-spawn.ts` | SvoFindSpawn.cs: TryFindSphereSpawn | Collision/origin/radius input and bool/out; voxel-spaced shells independent of motor state |
| `sphere-mover.ts` | SvoSphereMover.cs | Move → IsMoveComplete / MoveAndSlide → QuerySweep / ResolveSphere / ClipMove; IsSphereClear / SetLastClearPosition; explicit value/ref state |
| `walk-source.ts` / `fly-source.ts` | SvoWalkSource / SvoFlySource, SvoWalkInput.cs / SvoFlyInput.cs | NavigateTo / Cancel / Update produce deltas instead of appending to CameraFrame |
| `target-navigation.ts` | SvoTargetNavigation.cs, SvoProgressTracker; SvoMath.ShortestAngle | Approach / ClampTurnStep / GetYawToTarget / GetYawDiffToTarget / GetPitchToDirection / SmoothTurnRate; separate progress Evaluate/RecordDistance/Reset |
| `spawn-state.ts` | Unity SvoSpawnState/coordinator | One motion-frame-relative origin shared across movement modes and POI teleports |

`SvoCollisionEngagement` and `SvoNavigationResult` are shared contracts in separate files.

## Algorithm structure and adaptations

- **Traversal:** Slab intersection precedes voxel DDA. Ties use Z/Y/X order, including intermediate cells at the same ray parameter. Solid-exit hits retain raw cell identity. Uniform-region caching skips occupancy reads without skipping DDA boundaries.
- **Grid boundary:** The pinned Viewer returns empty occupancy outside the grid, and rays stop when leaving it. This is retained even though the current format documentation recommends solid bounds for some navigation consumers. The grid is not an implicit world wall.
- **Shape resolution:** Candidates use Z/Y/X enumeration, strict deepest-penetration comparison and X/Y/Z precedence for escape from inside a voxel. Resolution uses four projection passes. Sphere queries use a capsule with a zero-length inner segment. The additional `OverlapsSphere` and `OverlapsCapsule` APIs test strict geometric penetration; solver-based checks use the effective-correction tolerance.
- **Walking:** Integration uses a fixed 1/60 s step with a ten-substep cap, accumulated frame input and display interpolation. Grounding uses five probes and spring/damper support. A held floor supports the Held state until real collision can engage. Jumping requires release before retriggering. Lengths and speeds scale by units per meter; entry-rise candidates use bounded integer steps.
- **Flight:** Movement uses a nine-ray approximate sweep, first-winner distance ties, skin, three slide iterations, sphere depenetration and a last-clear fallback. This is **not exact sphere CCD**. Clearance queries follow the mover's resolution stages. Spawn search uses voxel-spaced shells with an internal work bound for extreme radius/resolution ratios; failure leaves the motor Held.
- **Target navigation:** Each source owns its progress state. Walk cancels a blocked target before producing movement; Fly returns its computed final frame. An inactive Fly progress gate retains blocked time while recording distance. Zero-time updates, redirects and cancellation have source-specific state transitions.

### Numerical representation

Vectors and scalar movement calculations use double precision. Some expressions differ from the TypeScript representation: angle conversion uses `Atan2 * 180 / PI` rather than a precomputed multiplier; Fly alignment uses a literal `.9` denominator rather than `.95 - .05`; initial DDA boundaries use division rather than reciprocal multiplication. Vector/AABB midpoint and spawn-reach products also have language-specific expression grouping. Such differences can affect low-order floating-point bits.

### Package extensions

Live navigation speed scaling, demand-relative progress thresholds, close-redirect protection, input validation, optional spawn adjustment and bounded search work extend the upstream behavior. Layered placement and required/preferred destination-space constraints have no one-to-one upstream module. They live under Runtime/Logic/Placement, not in the upstream-aligned Core directory or the multi-provider Composition directory; SvoFindSpawn remains in Core because the upstream sphere-spawn search exists. Unity coordination adds shared spawn capture/reset, movement-mode switching, pause handling and target markers.

## Data, ownership and platform boundaries

`SvoCollisionData` stores validated metadata and packed words. Copy, ownership transfer and array-backed borrowing are explicit contracts. Query readers use local caches; placement captures one reader per Step and passes it by ref through support/transition checks. Mutable scratch is not shared between instances. MemoryMarshal.Cast provides word views on little-endian platforms, with explicit little-endian reads as the big-endian fallback; borrowed byte-slice offsets are preserved. Normal candidates and sweep offsets use named readonly value arrays, preserving order and arithmetic grouping. JSON conversion and file/network IO belong to the Unity layer.

Runtime asynchronous operations use cancellation and main-thread frame yielding without package-created workers, explicit thread synchronization or blocking task waits. Native platforms retain asynchronous file IO and chunked HTTP receive handling. Web transport uses `DownloadHandlerBuffer`; engine/browser response buffers may coexist with the final managed array. Download size checks do not impose a hard peak-memory limit on those buffers.

The input adapter belongs to SplatCollision.Unity. Its device-reading partial conditionally uses the package version define plus ENABLE_INPUT_SYSTEM, or ENABLE_LEGACY_INPUT_MANAGER; Both selects the new backend once. The interaction/injection layer remains shared and compiles without either backend. Its named Unity.InputSystem reference is optional under Unity 6000.3. The base assembly has no PhysX dependency. Native integration is a separate optional package; GLB loading, NavMesh pathfinding and Viewer-wide application services remain outside scope.

## Upstream updates and verification

Use the module map to locate affected algorithms when updating the reference revision. Distinguish upstream behavior changes from language adaptations, package extensions and performance implementation details. Keep reference-query implementations independent of production helpers.

Verification includes the pinned upstream fixture, scalar differential fixtures, focused navigation/mover tests and deterministic C# traces. The upstream fixture covers rays, shapes, walking and walking-target input at a 1e-8 tolerance; it does not contain a Fly frame sequence. Local traces capture C# state transitions and ordered collision calls and serve a separate regression purpose. Exact trace comparisons require the same runtime and build configuration. Benchmarks use matched Release configurations and workloads.

See [Core checks](../Tools~/CoreChecks/README.md) for commands. For executed results, platform measurements and coverage gaps, consult the consuming project's validation record.


## 0.3 composition boundary

Core algorithms and ISvoCollision remain unchanged. Composition adds engine-free provider snapshots, operation scopes, source-bound lazy normals, strict residual/tolerance evidence and individual velocity constraints. SVO residual/constraint measurement extends rather than rewrites the upstream solver. Unity controllers enter Core with adjustSpawn:false after composition spawning; no fictitious common VoxelResolution is supplied.

Configure/Attach/Enter, Tick, teleport, reset and staged mode entry share complete operation scopes. Failure aborts the bool-only stack and invalidates the candidate without further queries; this is not full motor-state rollback. Failed Body teleports also discard queued MovePosition and interpolation tracking, including invalid-coordinate and unavailable-environment failures, while preserving committed position and LastQueryStatus. Viewer Held still detaches real collision and can defer walls. SplatBody is independent of Viewer motors and requires per-contact constraints, never normalized accumulated correction.

SplatBodyMotor and SplatBody share SplatCollision.Unity; they are logically separate integration/component classes, not separate assemblies. The motor source remains free of UnityEngine types and is included directly in engine-free checks. Composition owns query coordination, not body integration. No Core source change was needed for this consolidation.

## Engine-free assembly and directory dependencies

SplatCollision.Core.asmdef lives at Runtime/Logic/ and retains its original GUID and noEngineReferences=true. Core, Placement and Composition compile into that single assembly; Runtime/Unity/ is its parallel, separate engine assembly folder. Moving asmdef/Placement files does not change the underlying algorithms or Placement type/API identity. Provider/context types moved from the provisional Composition assembly into Core.

Core sources must not depend on Placement/Composition types. Placement may use Core internals and retains its per-Step reader reuse, but does not register providers or manage multi-source scopes. Composition may use Core and, for a genuine future combined search, Placement; no lower-level algorithm may depend back on Context. Source-layer tests plus CoreOnly / Placement / All compiler checks guard these directions without shipping extra assemblies.

## Query completeness and implementation limits

Public scope usage and controller/body semantics are documented in the [runtime API](../README.md#runtime-api). These are implementation limits, not public tuning settings:

- SVO residual tolerance is `scale * (1e-4 + 128 * doubleMachineEpsilon * canonicalMagnitude)`, independently evaluated in each source frame. No averaged voxel resolution represents the combined environment. Candidate scans cap at 262144 voxel positions; composed correction uses at most 16 sequential provider passes with complete final residual evaluation.
- Full caller/native buffers remain incomplete, never silently truncated. Unknown residual evidence cannot establish clearance or convergence; small strict penetration can legitimately satisfy tolerance. Deferred normals are bound to the winning source and valid operation scope.
- Body integration is discrete: at most .25 s, 64 substeps and half a radius of commanded travel per substep. Velocity is projected against individual contact half-spaces, with explicit nonconvergence failure, never inferred from accumulated positional correction.
- Native float precision/buffer limits, enabled local-PhysicsScene query proxies, synchronization and invalidation belong to the optional Unity Physics Extension. Native Rigidbody does not automatically respond to SVO geometry.
- Core's single-SVO spawn search remains available to direct Core callers. Controller adjustment uses bounded combined correction; Walk first attempts a frame-down floor ray. Ordinary geometry replacement/recovery does not relocate the committed pose automatically. Picked targets are source/revision-bound, while unrelated replacement does not cancel business targets.

Source-layer checks compile CoreOnly, Core + Placement, or all engine-free logic plus the Body motor source through Tools~/CompositionChecks with `-p:SourceLayer=CoreOnly`, `Placement` or `All`. Tools~/AllocationChecks calibrates a .NET allocation counter before warmed scope/ray/resolve checks; it is not a Unity/native allocation proof. Native/Web isolation compilation is not a Player build or platform certification.

## Shared navigation and shape visualization

SvoClickNavigation owns picking, target provenance/anchoring, marker and lifecycle. It depends on ISvoNavigationController / ISvoNavigationSteering, not concrete Walk/Fly types. Built-in steering adapters retain SvoWalkSource / SvoFlySource ordering, live speed and target drift semantics; the Core algorithms are unchanged. One navigator is rebound only after successful mode preparation. Custom component controllers may supply another strategy without changing shared picking/UI code.

Shape components own wire geometry; Editor selection adapters consume numerical poses through ISvoMotionShapeSource. Controller pose capture includes mapped axes and eye/center offsets without creating motors or querying geometry. Body capture uses its displayed body center. No runtime Controller retains OnDrawGizmosSelected geometry code.

Tools~/InputChecks compiles the actual device-reading partial in Legacy/New/Both/None configurations against explicit device doubles. This validates mappings and single-backend selection, not Unity legacy device/Player operation. Tools~/IsolationChecks can compile the complete Unity/sample layer with real optional input assemblies via LegacyInput/NewInput properties; Web input additionally uses the platform WebGLModule. Current Editor device tests exercise the active new backend separately.


## Unity usability and binding policy

Unity conversions copy components only; no implicit axis reflection, unit scaling or canonical transform. Scope extensions accept Unity Ray and world shape arguments but preserve numerical hit/status/residual contracts. The context one-shot ray helper owns/disposes its scope and resolves normals by default; its returned token cannot request deferred normals in another scope. Omitted nullable filter means All; an explicit default(CollisionFilter) remains zero layers. BeginQuery leases must be disposed; copies share disposal, and IsValid cannot enforce all synchronous-use rules.

Body does not require a concrete shape component. Creation/Reset may infer one unambiguous local shape; explicit configuration remains authoritative. Shape vocabulary remains sphere/capsule, and each relevant backend must support that shape/operation. No Box, generalized convex query or arbitrary-axis SVO capsule is added. Native enabled local-scene query proxies remain an implementation detail of the optional backend.

MotionFrame defines locomotion coordinates/Up, not scene-parent space or a representative source. Only Reset infers a parent frame. Explicit reference edits are reconciled on an operation, not by querying/mutating motors inside OnValidate. Rebinding starts from the current world eye, clears old transient state/spawn, and invalidates target navigation; same-anchor movement keeps the existing local state. Motion Frame and motion-anchor bindings keep no serialized hadFrame/hadRoot history. Empty/Unity-null motion references in Edit Mode use the world fallback; only a current nonzero-ID destroyed motion reference in Play requires explicit reconfiguration. Environment SvoCollider Roots are separate: intentionally clearing a previously bound source Root requires ConfigureRoot(null) or the Inspector’s Use world space Root action. Tilted Frame and SVO must have compatible capsule Up; a separate tilted Frame against an upright SVO remains Unsupported. Fly spheres are not subject to this capsule-axis rule.

SvoPlayerInput selects one target. Device frames and common interaction state feed an ISvoPlayerInputHandler; built-in Walk/Fly differences are confined to handlers/binding resolution. Custom exact-type factories are instance-local, run on binding rather than every frame, and never require controllers to read input devices. No global discovery framework or enabled-controller broadcast is introduced.

## Owner declaration and authoring validation

Controllers declare the effective driven GameObject as IgnoreOwner for every operation; click picking gets the same GameObject from the bound controller capability. The component host is only the default output for an empty binding. Motor eye-height conventions still apply to that output’s origin; the controller does not find or configure a view Camera. Unity adapters do not traverse Colliders or depend on PhysicsModule. The native backend interprets GameObject/Component owners as the object plus descendants, not ancestors. SVO continues to use source-component reference identity and preserves SvoCollider in hit.Feature. Passing an owner does not imply a backend-independent hierarchy rule.

The capsule Inspector preserves serialized values and reports nonfinite/nonpositive radius or total height below the diameter; height equal to diameter remains valid. It does not clamp or query, and runtime shape validation remains authoritative. Undo/Redo uses normal serialized-property binding.
