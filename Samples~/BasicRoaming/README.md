# Basic Roaming

A ready-to-play 8 m collision room. The room, camera, input, navigation and collision references are saved in the scene; no sample bootstrap script or Gaussian renderer is required.

## Run

1. Import **Basic Roaming** from Package Manager. If you already imported the old bootstrap sample, back up any local changes before reimporting.
2. Open **BasicRoaming.unity** from the imported sample folder under `Assets/Samples`.
3. Enter Play mode. The camera starts in Walk mode. Use the upper-left toolbar to switch between Walk and Fly or to teleport near the room center.

**Teleport near room center** runs a `Standable` SVO placement query around the center of the collision bounds. It uses the nearest standable sample in the search area and passes its eye position to `SvoRoamingController.TryTeleport`, preserving the current view rotation and locomotion mode. If the search fails, the player stays put and the toolbar shows the result.

WASD/arrow keys move, Space jumps, Shift/Ctrl speeds up/slows down, and Q/E descends/ascends in Fly. Drag with the left mouse button to look, or click to navigate. The scene already has `SvoPlayerInput`; it uses the legacy Input Manager or the optional Input System package according to the project's Active Input Handling setting. When both backends are available it uses the Input System only.

## Inspect the setup

The toolbar uses uGUI and TextMeshPro. In a fresh project, install **Unity UI** and **Input System** in Package Manager and import **Window > TextMeshPro > Import TMP Essential Resources** if needed. In the scene, expand **Roaming UI > Canvas > Toolbar** to inspect each button's **On Click** binding. The sample's EventSystem selects the input module that matches the project's Active Input Handling setting (New takes precedence in Both).

- **SVO Room** has an `SvoCollider` whose **Asset** is `Collision/Room.svocollision` and whose **Root** is the room Transform. **Load On Enable** loads the embedded collision data. The separate `SvoMotionFrame` uses the same Root and default SuperSplat-to-Unity mapping (flips Z).
- **Player Camera** has `SvoCharacterController` and `SvoFlyController`, both referencing the motion frame and their own `SvoCapsuleShape` / `SvoSphereShape`. Both leave **Driven Transform** empty to move the camera GameObject itself. `SvoRoamingController` switches the active motor and shares `SvoClickNavigation` between them. `SvoPlayerInput` references the roaming controller, navigation and camera.
- **Room visuals** contains five mesh renderers (floor and four walls). There are no PhysX colliders; hiding the meshes does not change SVO collision. The room root can translate, rotate or scale uniformly; shape dimensions are world lengths.

## Use your own SVO

`Collision/Room.voxel.json` contains the grid metadata and `Collision/Room.voxel.bin` contains the packed occupancy data. `Room.svocollision` binds the pair by Unity asset GUIDs. Unity imports it as an `SvoCollisionAsset` with embedded data, so the scene does not load the original pair from disk at runtime. Keep the pair and their `.meta` files so the source can be reimported.

To use another pair, select its `*.voxel.json` in the Project window and choose **Assets > Splat Collision > Create Source From Voxel JSON**. Put the matching `*.voxel.bin` beside the JSON, then assign the generated asset to the scene's `SvoCollider` and confirm the Root and coordinate mapping. See the package README for runtime loading and coordinate mapping details.
