# Architecture details

Read before changing launch/mode selection, the tick loop, serialization/weaving, transport, Editor tooling or tests. Assemblies and scripting defines are in `CLAUDE.md`.

## Mode selection
Matches are started by `ElympicsMatchLauncher` (`Runtime/Launcher/`).
- `ElympicsMatchLauncherBootstrap` creates it before the first scene loads, after initializing `ApplicationParameters` (env vars, command-line args, the WebGL URL query and Multiplayer Play Mode virtual-player arguments; see `Runtime/Util/Parameters/`).
- Unless the process is passive (online server or `ELYMPICS_LAUNCH_MODE` set), the bootstrap also starts a host bridge (`Runtime/Launcher/Bridges/`: WebGL or native) and emits `ready`. A host, game code (`Launch*Async`) or the Editor's Match Launcher window then launches matches. Each launch loads the gameplay scene and returns to the boot scene afterwards.

`GameSceneManager.ChooseDriver` (`Runtime/SceneManagement/GameSceneManager.cs`) picks what initializes a loaded gameplay scene. It checks in this order:
1. **Online server:** set by `ApplicationParameters`.
2. **Launch mode parameter:** `ELYMPICS_LAUNCH_MODE` runs one match in this process and quits after it (`LaunchDataFromParameters`, `ExitAfterMatchSink`). Multiplayer Play Mode virtual players get it by default (`PlayModeArguments`, with `Elympics:` player tags as overrides) and run as half-remote clients. When the process starts in another scene (a build's boot scene, or the main Editor's scenes that MPPM gives virtual players), the bootstrap loads the gameplay scene first (`ElympicsMatchLauncherBootstrap.LoadGameplaySceneForLaunchMode`).
3. **Session:** the launcher's current launch. Its `LaunchData` (`Runtime/Launcher/LaunchData/`) creates the mode's `GameSceneInitializer`.
4. **Suppressed:** the scene activated while its launch is being torn down.
5. **None:** the scene waits for a launch.

Configuration lives in the `ElympicsConfig` ScriptableObject (`Resources/Elympics/ElympicsConfig`), which holds a list of `ElympicsGameConfig` assets (tick rate, half-remote address, match settings). It holds no cluster endpoints: `ElympicsEndpoints` resolves them (test override, then `ELYMPICS_*` parameters, then the Editor preference in Preferences > Elympics, then Production; see `Documentation~/Endpoints.md`).

## Tick loop
All of this is in `Runtime/ElympicsSystems/`.
- **Timing:** `ElympicsBase` is subclassed by `ElympicsClient` and `ElympicsServer`. There is no bot class: bots run inside the server (`IsBot`, `PlayerHandlers/`). `ElympicsBase.Update()` runs a fixed-timestep accumulator. Each step calls `ElympicsFixedUpdate` then `ElympicsLateFixedUpdate`, and each frame ends with `ElympicsRenderUpdate(alpha)`.
- **Server tick:**
  1. Take the buffered inputs for the tick, or reuse the last one.
  2. Run RPCs, then `CommitVars`, then `ElympicsUpdate`.
  3. Build the snapshot.
  4. Pass it through `Runtime/Replication/ReplicationPipeline.cs`: change detection, interest management, prioritization, bandwidth scheduling, ack tracking, encoding.
- **Client tick:**
  1. Merge the received snapshot and reconcile against `Runtime/Prediction/PredictionBuffer.cs`.
  2. Pick the predicted tick (`ClientTickCalculator`).
  3. Send input.
  4. Apply the unpredictable state.
  5. Run RPCs, then `CommitVars`, then predicted input, then `ElympicsUpdate`.
  6. Store the predicted snapshot.
- **Game start:** the tick loop runs from server init, but the game starts only at `GameStartTick`. Clients send `ElympicsReadyMessage` (from `IElympics.MarkReady()`) once over the reliable channel, and again without a tick after each reconnect (the server ignores duplicates). Bots are always ready.
  - The ready message carries the client's predicted tick. When every human player is ready, `ElympicsServer.UpdateGameStart` schedules `GameStartTick` at the last ready tick plus the configured delay, never earlier than that delay after its own tick, and never later than that plus `PredictionHorizonTicks` (`TotalPredictionLimitInTicks + 2`). The configured delay is raised to at least `PredictionHorizonTicks` with more than one human, with `ReconciliationFrequency.Never` (nothing would correct a misprediction), and with no ready tick (a client that doesn't predict: `Never` in its own config, or an older version); see `ElympicsGameConfig.GetStartDelayTicks`. It reaches each connected human once in a reliable `ElympicsGameStartMessage` (`IFromServer`), resent after a reconnect; the server's own value is what local modes, bots and replays read (a recording stores it in `SnapshotSerializationPackage.GameStartTick`).
  - While exactly one human isn't ready (and reconciliation isn't `Never`), that player gets the delay once in a reliable `ElympicsStartDelayMessage` (`ElympicsServer.SendStartMessages`, resent after a reconnect), so its client predicts `GameStartTick` when it sends its ready message; a client that hasn't received it sends no tick. The server's start message overrides the prediction; if it differs, the client calls `IGameStartHandler.OnGameStartMoved` once (`ElympicsClient.ApplyServerGameStart`). Both messages are handed to the main thread by `ElympicsClient`, and the client keeps them across a reconnect. A reconnect drops the prediction only while its tick hasn't run yet; once it has, it stays `GameStartTick` until the server's start arrives (`IsGameStarted` still compares it with the restarted `Tick`). Local modes start the configured delay after `MarkReady()`.
  - Online, before the start is scheduled, the server holds player RPCs sent after its current tick, up to `PredictionHorizonTicks` ahead (`ElympicsServer.ShouldHoldPlayerRpc`), since a predicted start may cover them. A start scheduled later is always after the current tick, so older ones are ignored at once.
  - Inputs for ticks before `GameStartTick` are ignored when they are consumed: in the server loop, and in client prediction and resimulation. The server also ignores player RPCs sent before `GameStartTick` (`ElympicsServer.ShouldIgnorePlayerRpc`). Online, it is called when invoking, for RPCs with a player as the sender. In local mode, it is called when capturing, for `PlayerToServer` RPCs, because the sender doesn't show the direction there (it is the World outside input gathering).
  - `ElympicsBase.NotifyGameStartedIfReached` fires `IGameStartHandler` once. On the server, it runs after inputs and before RPCs; `ElympicsServer.OnGameStarted` sets the server-only `GameStartUtc` and starts `ElympicsScore`, which reads it.
  - `noPlayerTimeoutSeconds` (from server init, until a human connects) and `readyTimeoutSeconds` (from the first human connection) end the match with a null result. After the start, `EndGame()` with no result falls back to the score.
  - After the start, `ElympicsServer.TerminateIfPlayersLeft` runs every tick. Once `terminateWhenPlayersLeave` holds, it ends the match after `rejoinTimeoutSeconds` (counted in ticks), unless players rejoin first.
- **Game-facing API:**
  - `ElympicsMonoBehaviour` and `ElympicsBehaviour` (`Runtime/Behaviour/`).
  - Synced state: `ElympicsVar<T>`, `ElympicsList`, `ElympicsArray`, `ElympicsRandom`.
  - Callback interfaces in `Runtime/BehaviourPredefined/Interfaces/`: `IInputHandler`, `IUpdatable`, `IInitializable`, `IReconciliationHandler`, `IStateSerializationHandler`, `I{Server,Client,Bot}HandlerGuid`. All derive from the marker `IObservable`.

## Serialization and weaving
- **MessagePack:** inputs, snapshots, RPCs, match data.
- **Protobuf:** the game-engine host ↔ Unity process, NTP and logs.
- **RPCs** are implemented by IL weaving:
  - `Editor/Weaving/CodeGen/ElympicsILPostProcessor.cs` is an ILPostProcessor built on Mono.Cecil.
  - It validates `[ElympicsRpc]` methods: instance, non-virtual, void, non-generic, not overloaded, optional `RpcMetadata` parameter only.
  - It then injects capture/dispatch code into them (`Editor/Weaving/Components/Elympics/ElympicsRpcComponent.cs`).
  - Woven assemblies are marked with `ProcessedByElympicsAttribute`.
- **Build-only stripping** (`[ElympicsServerBuildOnly]`/`[ElympicsClientBuildOnly]`, user docs in `Documentation~/BuildOnlyStripping.md`):
  - `Editor/Weaving/CodeGen/ElympicsBuildOnlyILPostProcessor.cs` runs only in the player pass (no `UNITY_EDITOR`), on every assembly that `BuildOnlyAssemblies.IsMarkCapable` accepts (not the SDK, Unity or the BCL). It calls `BuildOnlyStripper.Process` (`Editor/Weaving/BuildOnly/`): collect marks (inheritance included), validate, replace bodies with `BuildOnlyStubEmitter` stubs that call `Runtime/Util/BuildOnly/BuildOnlyStubs`.
  - It's separate from the RPC ILPP and doesn't add `ProcessedByElympicsAttribute`. ILPPs chain in class-name order, so the RPC ILPP sees stubbed bodies.
  - Unity runs each ILPP twice per player build (an Editor pass with `UNITY_EDITOR`, then the player pass). `compiledAssembly.References` isn't transitive, so the build-only resolver falls back to the reference folders. A fully cached build runs no ILPP and replays no ILPP warnings.
  - The safety net is `Editor/BuildOnly/BuildOnlyStrippingReport.cs` (`IPostBuildPlayerScriptDLLs`, runs on cached builds too): `BuildOnlyBuildScan` re-collects marks in the staged DLLs, fails the build on any unstubbed target, logs the report and the warnings, and writes `Logs/ElympicsBuildOnlyStripping-*.txt`. It reads the build kind from constants in the built `Elympics.dll`.
  - Nothing checks stripping at launch: single-player and half-remote server matches in a client build with stripped server code run the stubs.

## Transport
Under `Runtime/GameEngine/Libraries/`:
- `Match/MatchTcpLibrary` provides WebRTC data channels, with the interfaces in `Elympics.MatchConnection`.
- `MatchTcpClients` holds the game-server clients.
- `UnityConnectors/HalfRemote` covers editor half-remote play.
- WebRTC `Other` (non-WebGL, uses `com.unity.webrtc`) and `WebGL` (browser, through `webrtc.jslib`) define classes with the **same names**. That lets `WebRtcFactory` stay free of `#if`, so keep the two implementations API-identical.

## Editor
- `Communication/`: the backend layer. `ElympicsEditorApi` makes the anonymous region lookup (`elympics_list_regions`) and `IEditorApiTransport` (`EditorApiTransport.cs`) sends it. The SDK has no developer-account features; `DeveloperAccountPrefsCleanup` deletes the old login EditorPrefs on Editor load.
- `WebGLUploader.cs` and `StreamingAssetsLayout.cs`: `PrepareStreamingAssetsFiles` checks a StreamingAssets content folder and lists its files, adding `variants.meta.json` for Addressables variants. games-build-pipeline's `BuildCommand.cs` calls it (see `AssemblyInfo.cs`) and uploads the files itself. That method, `StreamingAssetsLayout` and the `variants.meta.json` format are a contract with gbp's `Elympics.Editor.BuildPipeline`: change them only together with gbp. The upload contract (content types, write order, one-shot versions) is documented in gbp's `bucket-tools/README.md`.
- `Config/`: `ElympicsConfig` and game config editors, the Elympics page of Project Settings (`ElympicsSettings`: games list, game config inspector, scripting defines; list edits in `GameConfigList`).
- `UnityCli/` (`Elympics.Editor.UnityCli`): the `[CliCommand]`s. `Internal/` holds the argument, error and web helpers plus the launch record, and `PackageUpdates/` the git-based package updater.
- Custom inspectors and drawers, some in UXML/UI Toolkit.
- `SceneNetworkIdAssigner`, `Replay/`.

## Tests
- **`Tests/Editor/BuildOnly`** (category `BuildOnly`): calls `BuildOnlyStripper.Process` on Cecil copies of the fixture assemblies in `Fixtures/` (the Editor never strips them), with golden-IL, byte-level, runtime-behaviour and post-build-scan tests.
- **`Tests/Editor`:** RPC weaving validation, endpoint resolution, the Editor API, and `UnityCli/` (the CLI commands). `EditorApiFakes` (`FakeTransport`, `EditorApiScope`) fakes the backend.
- **`Tests/Runtime`:** runs in the editor only (all player platforms excluded).
  - Uses NUnit and NSubstitute. Runtime internals are visible to `DynamicProxyGenAssembly2` so they can be mocked.
  - Shared mocks and asserts are in `Tests/Runtime/Common/` and `Tests/Runtime/Util/`.
- **`Tests/Runtime/AssemblyCommunicator`:** deliberately references only `Elympics.Core`, to exercise the cross-assembly event API from outside.

