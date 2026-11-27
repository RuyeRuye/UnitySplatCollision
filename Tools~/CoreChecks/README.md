# Core checks

Command-line collision, movement and regression checks. Requires .NET 10. Run the commands below from the project root. Unity does not import Tools~.

## Commands

```sh
# Pinned upstream fixture and scalar differential checks:
dotnet run -c Release --project Packages/SplatCollision/Tools~/CoreChecks/CoreChecks.csproj -- Packages/SplatCollision/Tests/Fixtures/upstream-1.43.3.json
# Public API snapshot and deterministic frame/collision-call traces:
dotnet run -c Release --project Packages/SplatCollision/Tools~/CoreChecks/CoreChecks.csproj -- Packages/SplatCollision/Tests/Fixtures/upstream-1.43.3.json --capture Temp/core-snapshot
# Seeded empty/solid/periodic/deep-sparse query and mover workloads:
dotnet run -c Release --project Packages/SplatCollision/Tools~/CoreChecks/CoreChecks.csproj -- Packages/SplatCollision/Tests/Fixtures/upstream-1.43.3.json --extra-bench
```

`--bench <path-to-real.voxel.json>` additionally measures synthetic-room queries, paired real-data copy/validation and real-data queries. Use matching Release configurations, arguments and warmup conditions for comparisons. Runtime, CPU load and sampling order affect the measurements.

`--placement-bench` measures warmed, reusable-workspace placement searches on deterministic 32³ floor and sparse trees (Surface, Standable and LocallyReachable). It reports median/p95 per complete search, managed allocation, and a compact result trace. Query and placement timing are separate workloads; these .NET results are not Unity Mono or IL2CPP measurements.

## Capture output

`--capture <prefix>` writes two files:

- `.api`: exported Core types and declared public members, including parameters, default values and attributes.
- `.trace`: deterministic Walk/Fly source and motor state, sphere-mover results, and ordered scripted collision calls. Floating-point values use exact bit representations. Scenarios include redirects, live-speed changes, zero-time updates, progress gating, cancellation and lifecycle transitions. Capture also checks focused invariants.

Exact comparisons require the same runtime and build configuration. API snapshots identify interface changes; traces identify changes in the exercised behavior. Neither establishes equivalence outside those scenarios. Local C# traces are separate from the upstream fixture, which contains no Fly frame sequence.

## Reference data

The pinned upstream fixture and six scalar differential layouts run independently of capture. This tool reads the existing fixture and does not execute the optional TypeScript generator. The generator is only needed to regenerate reference data from the pinned upstream checkout.

See [Porting architecture](../../ThirdParty/PORTING.md) for source correspondence. Platform results and performance measurements are recorded separately in the consuming project's validation documentation.
