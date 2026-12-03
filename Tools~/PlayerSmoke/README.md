# Player smoke tests

Native and Web Player checks for embedded assets, dynamic loading, collision and movement. Unity does not import Tools~. The JavaScript runners require Node 24+; Web runs also require an installed Chromium browser. Run runner commands from this directory.

1. Copy **all four C# files** (`SvoPlayerSmoke`, `SvoRuntimeBenchmark`, `ScalarReferenceSvoQueries`, `ScalarReferenceSvoSurfaceNormal`) into an imported test folder with an asmdef referencing SplatCollision.Core and SplatCollision.Unity.
2. Through the Editor, create/save a minimal scene with a MainCamera and SvoPlayerSmoke. Assign a real imported SvoCollisionAsset to the harness's **Embedded** field. No Gaussian renderer or POI scene is required.
3. Switch the active build target first, wait for target-specific compilation to finish, then build that scene. Choose a Web template compatible with the harness and its input requirements.
4. **Self-contained test first:** do not place the original JSON/BIN in the output. Run `node native-smoke.mjs <Smoke.exe> <output-prefix> --embedded-only`, or append `--embedded-only` to the browser command below. This proves the packed SO can run without source-file IO.
5. **Dynamic test next:** copy the actual 1.1 pair to `StreamingAssets/SplatCollisionSmoke/scene.voxel.json` and `scene.voxel.bin` in the **build output** (Windows: `<name>_Data/StreamingAssets`; Web: `<build>/StreamingAssets`). Run the supplied native/browser runner without the embedded-only option. This exercises FileStream/native chunked HTTP or the buffered Web transport in addition to the embedded asset.
6. The runner starts a loopback-only HTTP fixture server; native dynamic mode requires it (`--svo-test-root` is passed automatically). Native exits 0 only on success and prints `SPLAT_COLLISION_SMOKE_PASS`. Example commands:

```sh
node native-smoke.mjs <Smoke.exe> <temporary-output-prefix> --embedded-only
node native-smoke.mjs <Smoke.exe> <another-output-prefix>
node browser-smoke.mjs <Web-build-folder> <Chrome-executable> <temporary-output-prefix> --embedded-only
# After copying the pair into the output:
node browser-smoke.mjs <Web-build-folder> <Chrome-executable> <another-output-prefix>
```

The runner serves only the build directory on loopback, uses an isolated temporary browser profile, blocks external page requests, retains the Chromium sandbox, and closes only its own browser/server. Logs and a screenshot are saved. No browser automation package or remote service is used.

The supplied checks expect ground at world (2,-1.2,0). Use the matching fixture and mapping, or adapt the fixture-specific expectations to the selected asset. Checks include world rays, sphere/capsule collision, actual-data walking/jumping, three-dimensional flight, async ground placement, cancellation retaining ready data, and unload. Dynamic runs additionally check inferred HTTP pairs with query/fragment, explicit BIN overrides, truncated/trailing bytes, oversize metadata and active cancellation against delayed HTTP responses; failures retain ready data/version. `smoke-transfer-fixtures.mjs` supplies only local synthetic test responses. This is not an interactive full-Gaussian browser benchmark.

## Timing and memory interpretation

The same binary compares retained scalar query/normal algorithms against production queries on identical seeded input and interface dispatch. The scalar provider reads packed words through its own byte-array little-endian decoder rather than the production word-accessor path, so decoder costs are included independently. This is a same-binary algorithm comparison, not a comparison between separately built releases. Sweep uses the same SphereMover with each query provider. Each group uses three warmup batches and eleven measured samples of four batches; median and empirical p95 (the maximum of eleven samples) are reported. Arrays/delegates are created outside the allocation counter.

`SVO_LOAD_PHASE` separates loading from the benchmark. `loadAndChecksSeconds` includes the benchmark and all checks, so comparisons require the same harness workloads. The embedded byte array is already deserialized before Start/monoBefore; a small subsequent delta does not mean the payload consumes little memory. Dynamic mode deliberately retains an embedded asset while loading a second payload. `monoObservedMax` is sampled, `allocated` is Unity's observed total allocated memory, and browser JS heap is another distinct metric: none proves complete RSS, browser/GPU peaks, or full-renderer memory. Generated IL2CPP/C++/PDB backup folders are not collision payload.

Web transport uses DownloadHandlerBuffer rather than managed receive callbacks. Engine/browser full-response storage may overlap the final managed array; progress limits are not a hard browser-memory ceiling. Keep this cost distinct from native pooled chunks.

## Query domain and integration scope

This harness creates SvoCollider sources and uses the 0.3 default service plus separately configured controller shapes. It does not bind controllers to a representative SVO, and does not install or create a Unity Physics backend. Native backend behavior is covered separately by that extension's PlayMode tests. A smoke pass does not establish Body–Body dynamics, exact CCD, combined Placement, or browser input/focus behavior; interactive input still needs its own Player validation. Never retain a combined query scope across the harness's async loading/placement operations.
