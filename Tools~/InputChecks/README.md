# Input backend source checks

Run from the package directory:

```sh
dotnet run --project Tools~/InputChecks/InputChecks.csproj -p:Backend=Legacy
dotnet run --project Tools~/InputChecks/InputChecks.csproj -p:Backend=New
dotnet run --project Tools~/InputChecks/InputChecks.csproj -p:Backend=Both
dotnet run --project Tools~/InputChecks/InputChecks.csproj -p:Backend=None
```

The project compiles the actual SvoPlayerInput.Backends.cs with explicit device doubles. It checks key/button/release mappings, look normalization, device loss and compile-time single-backend selection. Both must not call the legacy API, even when new-system devices are absent. None must remain inert. These are not real Unity legacy-device, browser or Player tests.

For real-module compilation, Tools~/IsolationChecks supports LegacyInput=true, NewInput=true with InputSystemAssembly pointing to Unity.InputSystem.dll, and AdditionalDefines=UNITY_WEBGL with WebGLManagedDir pointing to the installed WebGL platform Managed directory. UnityManagedDir supplies the standard engine modules. Enabling LegacyInput adds InputLegacyModule; Web input adds WebGLModule. These remain source checks, not Player builds.

The Unity PlayMode suite separately tests real Input System device events, input injection/cleanup, UI pause and shared navigation switching. A new-only Editor does not validate actual legacy device operation; do not change the user's Active Input Handling or restart their Editor just to disguise that limitation.
