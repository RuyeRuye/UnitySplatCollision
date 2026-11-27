# Porting architecture

Reference: SuperSplat Viewer **1.43.3**, commit `453059cefd395e51444188a9909df0b617e3b819`.
License and attribution: [SuperSplatViewer-LICENSE.txt](SuperSplatViewer-LICENSE.txt) and [NOTICE.md](NOTICE.md).

## Design principles

The Core implementation follows the upstream domain vocabulary, module responsibilities, algorithm stages and call flow. C# naming and type conventions apply: PascalCase members, I-prefixed interfaces, double-precision value vectors, bool/out query results and readonly memory views. Exceptions represent invalid input; cancellation tokens control asynchronous operations.

Core contains packed data, collision queries, numerical motors, navigation input sources and placement queries. These runtime algorithms execute on the CPU without Compute Shader queries or GPU readback. Unity provides world-space mapping, transport, assets, component lifecycle, input adapters and presentation. Motors operate on numerical poses rather than engine camera objects. Navigation sources generate movement input; they do not load collision data or move a Transform directly.

Core `QueryCapsule` takes the **inner-segment half-height**. Unity `SvoCollider` and `SvoCollisionInstance` provide world-space convenience methods such as `Raycast` and `ResolveCapsule`; the latter takes **total capsule height**. These interfaces serve different coordinate and type boundaries.

## Module and method map

Paths below are relative to Runtime/Core unless marked Unity.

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
| `spawn-state.ts` | Unity SvoSpawnState/coordinator | One source-relative origin shared across movement modes and POI teleports |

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

Live navigation speed scaling, demand-relative progress thresholds, close-redirect protection, input validation, optional spawn adjustment and bounded search work extend the upstream behavior. Layered placement and required/preferred destination-space constraints have no one-to-one upstream module. Unity coordination adds shared spawn capture/reset, movement-mode switching, pause handling and target markers.

## Data, ownership and platform boundaries

`SvoCollisionData` stores validated metadata and packed words. Copy, ownership transfer and array-backed borrowing are explicit contracts. Query readers use local caches; placement captures one reader per Step and passes it by ref through support/transition checks. Mutable scratch is not shared between instances. MemoryMarshal.Cast provides word views on little-endian platforms, with explicit little-endian reads as the big-endian fallback; borrowed byte-slice offsets are preserved. Normal candidates and sweep offsets use named readonly value arrays, preserving order and arithmetic grouping. JSON conversion and file/network IO belong to the Unity layer.

Runtime asynchronous operations use cancellation and main-thread frame yielding without package-created workers, explicit thread synchronization or blocking task waits. Native platforms retain asynchronous file IO and chunked HTTP receive handling. Web transport uses `DownloadHandlerBuffer`; engine/browser response buffers may coexist with the final managed array. Download size checks do not impose a hard peak-memory limit on those buffers.

The input adapter belongs to SplatCollision.Unity, guarded by the package version define and ENABLE_INPUT_SYSTEM. Its named Unity.InputSystem reference is optional under Unity 6000.3. PhysX collision, GLB loading, NavMesh pathfinding and Viewer-wide application services are outside this package's scope.

## Upstream updates and verification

Use the module map to locate affected algorithms when updating the reference revision. Distinguish upstream behavior changes from language adaptations, package extensions and performance implementation details. Keep reference-query implementations independent of production helpers.

Verification includes the pinned upstream fixture, scalar differential fixtures, focused navigation/mover tests and deterministic C# traces. The upstream fixture covers rays, shapes, walking and walking-target input at a 1e-8 tolerance; it does not contain a Fly frame sequence. Local traces capture C# state transitions and ordered collision calls and serve a separate regression purpose. Exact trace comparisons require the same runtime and build configuration. Benchmarks use matched Release configurations and workloads.

See [Core checks](../Tools~/CoreChecks/README.md) for commands. For executed results, platform measurements and coverage gaps, consult the consuming project's validation record.
