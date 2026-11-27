# Basic Roaming

1. Import this sample from Package Manager.
2. Open an empty scene, add an empty GameObject, and add **SvoBasicRoaming**.
3. Enter Play mode. A five-sided 8 m room and an eye camera are generated.
4. With Input System installed: WASD/arrows, Space, Shift/Ctrl, left-drag to look, short left-click to walk. With Active Input Handling set to New or Both, the conditional input adapter attaches automatically after the scene loads.
5. Without Input System: the sample still compiles. Feed `Character.SetMoveInput`, `AddLookDelta`, `SetJumpHeld` or `ClickToMove.TryNavigate` from your own input layer.

The visible boxes share a simple Mesh and have no PhysX colliders. All queries and movement use the synthetic packed SVO. No Gaussian renderer, URP-specific API, external asset, Web worker, or network service is needed. Root translation/rotation/uniform scale can be changed live; do not use nonuniform scale. Other cameras in a nonempty scene may compete with the sample camera.

For dynamic files instead of synthetic data, create a `SvoCollider`, call `ConfigureRoot(root)`, await `LoadAsync(metadataLocation, binaryLocation, token)`, then configure a character with that collider. In a Player use a real file/URI or `Application.streamingAssetsPath`, not an Editor `Assets/` path.
