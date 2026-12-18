# Shared agent memory

Important, non-obvious knowledge about this package. Use this file as your memory for this package instead of your local/auto memory.

- Add an entry when you learn something important that the code, git history or CLAUDE.md doesn't already say. Update or remove an existing entry instead of duplicating it.
- Every entry has **Rule**, **Reason**, **Example** and **Time scope** (the condition under which to rewrite or remove it). Remove or rewrite entries whose time scope has passed.
- No personal or machine-specific data (user names, home-dir paths, local tool locations).
- Entries are grouped under `## Category` headings, each entry a `### Title`. Put a new entry under the category that fits, or add a new category if none does.
- After every edit, regenerate `MEMORY.short.md` (CLAUDE.md imports it, so every character is paid on every request):
  - The same category headings, one bullet per entry: its title and the core of its Rule, at most ~120 characters. No Reason/Example/Time scope.
  - Leave out entries whose rule `CLAUDE.md` already states.
  - Situational entries (needed only in one kind of task) go under the final `## Situational (see MEMORY.md)` heading as a title-only label of at most 30 characters.

## Code

### jslib/jspre are ES2020 and call C# through makeDynCall
- **Rule:** no syntax newer than ES2020 in `.jslib`/`.jspre` files (no class fields, no `||=`; `?.` and `??` are fine). Call C# callbacks with `{{{ makeDynCall('vii', 'callback') }}}(a, b)`, never `Module.dynCall_*`. Don't put Emscripten macros in `.jspre` files. Prefix every top-level identifier and `$` library symbol with `Elympics`/`elympics`: a game's other packages may ship the same upstream library (e.g. `com.unity.services.wire`'s WebSocket.jslib).
- **Reason:** Unity 6.3–6.4 ship Emscripten 3.1.39 (acorn and Closure at ES2020; Unity 6.5+ ship 4.0.19). `tsc` doesn't reject newer syntax, so `check_js.sh` also parses with acorn. `makeDynCall` works with "Use WebAssembly.Table" on and off, and Emscripten adds `getWasmTableEntry` automatically; `.jspre` files are inserted verbatim. With the Table off, a `dynCall_<sig>` that isn't exported turns the call into a silent no-op (only assertion builds throw), so WebGL callback changes need a run with the Table off and on.
- **Example:** a canary `a ||= 1` passed `tsc` and failed the acorn step. The removed `dynamicCall.jspre` polyfilled `Module.dynCall_*` with `getWasmTableEntry`.
- **How to check callbacks:** build a scratch project's WebGL client four times (Table off/on × development/release), serve it locally, and drive it with headless Chromium (Playwright): on `ready`, call `window.elympicsHost.launchHalfRemoteClient(gameId, { serverAddress: '127.0.0.1:<web port>', playerIndex: 0 })` against a standalone half-remote server (`--elympics-launch-mode=halfRemoteServer`; the gameplay scene must be in its build), and expect `launchSucceeded`. WebSocket callbacks need a probe against a local echo server. On 2026-10-14 all four builds passed on 6000.3.10f1.
- **Time scope:** If the minimum Unity version reaches 6.5 (Emscripten 4.x), raise the ES level and the acorn `ecmaVersion`.

### Cross-assembly use needs an asmdef reference
- **Rule:** when a file starts using another assembly's types, add the source assembly (usually by GUID) to the consuming `.asmdef` `references`. `InternalsVisibleTo` alone doesn't make a type resolvable. When sweeping for affected files, also grep factory/constructor call sites, because `var`-inferred types never appear as text.
- **Reason:** a present `InternalsVisibleTo` looks like enough on inspection, and a type used only through `var` is missed by a type-name grep. Both misses only surface as a Unity compile error.
- **Example:** `WebGL/WebRtcClient.cs` (`Elympics.WebRtc.WebGl`) started using `IDataChannel` and needed `Elympics.MatchConnection` (`86d779950baf55b4783b8ef7d9337d73`) in its references. `var webRtcClient = WebRtcFactory.CreateClient(WebRtcConfig.Default);` in `Tests/Runtime/UnityConnectors/HalfRemote/HalfRemoteGameEngineServerTests.cs` was missed by a type-name grep. Other GUIDs: `Elympics.WebRtc.Common` `e2a0cb92652b07d409c674525eba884a`, `Elympics.WebRtc.Other` `598d50f0b99ecc342bb6bff69c950dbd`, `Elympics.WebRtc.WebGl` `884c905e7a86c7444ad05287e5b8b669`, `Elympics.WebRtc` `859bd52dcb739c84bb2b971eecc6b4e4`. `Tests/Runtime/Elympics.Tests.asmdef` uses assembly names instead of GUIDs.
- **Time scope:** If the asmdef layout changes (assemblies merged or split, GUIDs changed), update or remove this.

### Create a handshake's completion source before connecting; build WebRtcConfig from Default
- **Rule:** a completion source or subscription that catches an async server reply must exist before the call that can trigger that reply. Build `WebRtcConfig` as `var c = WebRtcConfig.Default; c.X = …;`, never as a bare `new WebRtcConfig { … }`.
- **Reason:** `GameServerClient` completes the handshake with `_sessionConnectedTcs?.TrySetResult(message)`, so a `ConnectedMessage` that arrives before the TCS exists is dropped silently. The client then waits out `SessionConnectTimeout`, and this only shows up against a real server. A bare initializer leaves `IceServers` null, so `Other/WebRtcClient` throws `ArgumentNullException`. A refactor can revive a code path that never actually ran, so don't assume that path is correct just because it predates your change.
- **Example:** splitting "connect the transport" from "wait for Connected" left TCS creation in the second step, and the server's immediate reply raced it.
- **Time scope:** If `GameServerClient` stops waiting for `ConnectedMessage` through a completion source, drop the first part. If `WebRtcConfig` gets non-null field defaults, drop the second.

### An open WebRTC data channel doesn't mean the peer listens yet
- **Rule:** before a client sends a message that must arrive (a join), wait for one reply from the peer over the same channel. Opened channels on the client side aren't enough.
- **Reason:** the answering side binds its message handlers in `OnDataChannel`, which can fire after the offering side's channels report open, and libwebrtc drops what arrives in between.
- **Example:** a half-remote client sent PlayerConnected 0.1 ms before the server logged "Data channel created: reliable", so the player never joined (PlayMode CI, 2026-12-04). `HalfRemoteMatchConnectClient` now repeats NTP requests until the server answers one.
- **Time scope:** If the server binds handlers before answering the offer, remove this.

### UITK Bind() discards earlier .value writes
- **Rule:** don't set a bound field's `.value` during `CreateInspectorGUI`/`PrepareInspectorTree`. Write the serialized property instead, or derive the value in `ElympicsGameConfig.OnValidate` or a computed property.
- **Reason:** binding runs after tree construction (`InspectorElement` and Unity's inspector path both bind after building the tree) and overwrites the write with no error. Writing after the bind instead dirties the asset just because a window was opened. Unbound fields set with `SetValueWithoutNotify` aren't affected.
- **Example:** re-deriving `scenePath` next to the initial `Update*()` calls in `ElympicsGameConfigEditor` compiled, looked right, and did nothing.
- **Time scope:** If `ElympicsGameConfigEditor` stops using UI Toolkit binding, remove this.

### Multiplayer Play Mode's CurrentPlayer throws without the package
- **Rule:** read Multiplayer Play Mode state only through `PlayModeInstance` (`IsVirtualPlayer`, `Tags`, `PlayerName`), never `CurrentPlayer` directly. It reads `CurrentPlayer` only under `ELYMPICS_MPPM`, a `versionDefines` entry of `Runtime/Elympics.asmdef` set when `com.unity.multiplayer.playmode` is installed. That define exists only in the `Elympics` assembly, so MPPM code in other assemblies goes through `PlayModeInstance` too. Compile both sides of the define: CI testing projects don't have the package.
- **Reason:** in 6.3, `Unity.Multiplayer.PlayMode.CurrentPlayer` (in the built-in `UnityEditor.MultiplayerModule`, so it always compiles) throws a NullReferenceException from `IsMainEditor` and `Tags` (from `SystemDataStore.GetMain`) when the package isn't installed, which is most games. Without the define, `PlayModeInstance` returns the main Editor's answers without calling it; with it, a narrow `catch (NullReferenceException)` stays as a safeguard. The answers are process-constant and cached, which also keeps inspector repaints cheap.
- **Example:** an `[InitializeOnLoad]` static constructor threw on Editor reload in a host without the package. A catch-all around every read used to hide that, with a throw on each reload.
- **Time scope:** If Unity stops throwing there, drop the catch. If Elympics starts depending on the package, drop the define.

### Multiplayer Play Mode virtual players run the main Editor's scenes
- **Rule:** don't assume a virtual player starts in the scene its role needs. Code that must run in a particular scene loads it itself (as `ElympicsMatchLauncherBootstrap` does for the gameplay scene whenever the launch mode parameter is set, in virtual players and builds alike). To check MPPM end to end, read the virtual players' logs (where: see "Driving Multiplayer Play Mode virtual players"); the active players and tags are in `Library/VP/SystemData.json`.
- **Reason:** MPPM opens in each virtual player the scenes open in the main Editor when play mode starts, and scenes loaded during play mode aren't mirrored. A Match Launcher launch first switches the main Editor to the boot scene, so virtual players got the lobby and their launch mode parameter, which starts a match only in the gameplay scene, never fired.
- **Example:** on 2026-10-14, both virtual players logged `LaunchMode: halfRemoteClient` with indices 0/1 and then sat in the AsyncGame lobby. After the fix, both joined. The fix was later generalized to any process started with the launch mode parameter in a non-gameplay scene (a build whose first scene is a boot scene). The server waits for as many players as the game config's test players, so a 2-client check needs at least 2.
- **Time scope:** If MPPM gets per-player scene setup, revisit.

### Vendored dependencies: Elympics names, own GUIDs, name references
- **Rule:** a vendored source dependency gets `Elympics.`-prefixed assembly names and fresh asset GUIDs (never the upstream `.meta` files). Elympics and PlayPad asmdefs reference it by name, not GUID. When re-vendoring, regenerate the GUIDs again and keep the `.<name>.repo`/`.sha1` provenance files.
- **Reason:** with upstream GUIDs, a game that also installs the official package can't import it ("GUID … conflicts … immutable folder"). Unity rejects duplicate asmdef names even when one is excluded by `defineConstraints`, so a "switch off our copy" approach is impossible. After an asmdef's GUID changes, Unity's compilation pipeline keeps resolving the old GUID (it survives refresh, a successful compile and a forced reimport), so GUID references to the new GUID fail in projects that upgrade.
- **Example:** UniTask 2.5.10 is `Elympics.UniTask*` in `Elympics.Cysharp.*`; MessagePack is `Elympics.MessagePack*` with its namespace unchanged, so `mpc` output is identical. Vendored BCL DLLs are different: from Unity 6000.5 the Editor references its own `BCLExtensions` (Unsafe, System.Text.Json, System.Collections.Immutable, …) in every script assembly, so a vendored copy needs the plugin define constraint `!UNITY_6000_5_OR_NEWER` (CS0433 otherwise). Precompiled DLLs that reference the renamed copy (`Elympics.Google.Protobuf`, `Elympics.Microsoft.NET.StringTools`) then fail in the player linker (compiles pass), so each has a `Unity6000.5/` copy whose reference was rewritten with Mono.Cecil to `System.Runtime.CompilerServices.Unsafe` 6.0.0.0; when re-vendoring either DLL, regenerate that copy.
- **Time scope:** If Unity package management can share or isolate dependencies between packages, revisit.

### Vendored test DLLs are explicitly referenced
- **Rule:** every precompiled DLL the package ships (also under `Tests/`) has `isExplicitlyReferenced: 1` in its `.meta`, and the asmdefs that use it list it in `precompiledReferences` (with `overrideReferences: true`).
- **Reason:** an auto-referenced DLL is handed to every script assembly of the platforms it's enabled for, other packages' included, and games import the package's `Tests/` DLLs even when its tests aren't testable. `NSubstitute.dll` carries its own `System.Threading.Tasks.ValueTask<T>`, which clashes with netstandard 2.1 wherever code names `ValueTask`.
- **Example (2026-12-03):** with com.unity.pipeline 1.0.0, `Unity.Pipeline.Attributes` (`CommandReader.cs`) failed with CS0433 `ValueTask<TResult>` in both NSubstitute and netstandard, until the SDK's `NSubstitute.dll` became explicitly referenced. Released SDK versions up to 0.30.0 still have the auto-referenced DLL, so games on them can't move to pipeline 1.0.
- **Time scope:** If the package stops shipping precompiled DLLs, remove this.

### com.unity.webrtc runs native threads in every Editor; ELYMPICS_LAZY_WEBRTC_CONTEXT stops them
- **Rule:** in Unity projects that run Editor-only work (CI testing projects, measurement projects), define `ELYMPICS_LAZY_WEBRTC_CONTEXT` so the WebRTC context starts only when Elympics creates a peer connection. Code that creates `RTCPeerConnection` in the Editor must call `EditorWebRtcContext.EnsureInitialized()` first. Tests that start it dispose it once per fixture (NUnit `[OneTimeTearDown]`), after a `[UnityTearDown]` that waits about 0.5 s for libwebrtc to wind down the closed connections, never per test or right after closing. `[UnityOneTimeTearDown]` needs UTF 1.5+, and `package.json` declares 1.4.6. Unsubscribe native peer-connection and data-channel callbacks before disposing the owner. Treat a SIGSEGV with `libwebrtc.so` frames, or a glibc heap error on quit, as this issue.
- **Reason:** com.unity.webrtc 3.0.0 (the latest; no fix available) starts its native context after every assembly reload (`ContextManager`, `[InitializeOnLoad]`), even when nothing uses WebRTC. Its threads crashed Unity during `ReloadAssembly` (exit code 255) and probably on quit. The define is opt-in, because a game that uses com.unity.webrtc itself in the Editor needs the context running. `EditorWebRtcContext` uses webrtc internals (`s_context`, `InitializeInternal`, `DisposeInternal`, the `ContextManager` handlers); `TestEditorWebRtcContext` fails when they disappear.
- **Example:** a PlayPad EditMode job on 6.6 crashed right after compiling, before any test ran (`Native stacktrace: … libwebrtc.so … Begin MonoManager ReloadAssembly`). With the define, the host Editor showed `s_context == null` after reloads, and the half-remote `WebRtcTest` still connected. A PlayMode job on 6.3 (2026-10-27) passed every test, saved the results, then aborted on quit (`tcache_thread_shutdown(): unaligned tcache chunk detected`, exit code 134), because `WebRtcTest` had started the context. `test.sh` takes the outcome from saved results after such a crash. Disposing it per test then crashed PlayMode jobs a few ms after a `WebRtcPlayer` test closed its connection (SIGSEGV in `libwebrtc.so`, or the same tcache error); with the fixture-level dispose after the drain (2026-12-04), the next CI runs passed. On a runner cache miss (`Failed to extract cache`), `create_testing_project.sh` runs its "Importing the project" Editor before it sets the define, so that run can crash on quit with these frames: `create-testing-project:newest` on 6000.6.4f1 ended with "Failed to import project", exit 255 (2026-12-03). The next pipeline passed with no change.
- **Time scope:** If com.unity.webrtc fixes its Editor lifecycle, or Elympics stops depending on it, remove the define and this entry.

### WebGL size: unused components in a linked assembly keep their engine modules
- **Rule:** keep optional components that use an engine module (2D physics, Animation, uGUI…) in their own assembly that runtime code of the always-linked assemblies never references, and give that assembly no load-time hooks (`[RuntimeInitializeOnLoadMethod]`, static self-registration, `[Preserve]`). Core code reaches them only through interfaces or base types they implement (e.g. `ElympicsPhysicsSimulatorBase<T>`). Don't enable vendored-library features that add components (UniTask's uGUI/physics triggers). Measure size changes with a fresh project's WebGL build, not the host.
- **Reason:** IL2CPP stripping keeps MonoBehaviour-derived types of a linked assembly even when no scene uses them, and each keeps its engine module and the module's dependencies. The host project can't show a minimal game's size: its config pulls in the samples, which link uGUI.
- **Example:** UniTask's triggers kept uGUI, UI Toolkit, TextCore, IMGUI, Tilemap and 2D physics in every Elympics WebGL build (a minimal game went from 29.8 to 20.2 MB raw when they were disabled). Moving the 2D and Animator synchronizers to `Elympics.Physics2D`/`Elympics.Animation` took it to 18.5 MB; a scene with the 2D synchronizer links `Elympics.Physics2D` and the 2D module again. An empty 6.3 project is 13.9 MB.
- **Time scope:** If Unity's linker stops preserving unused MonoBehaviours, or CoreCLR players change stripping, re-measure and update.

### com.unity.webrtc disposes every native object on Application.quitting in players
- **Rule:** code that may run during player shutdown (`Disconnect`, `Dispose`, `OnDestroy`) must tolerate `ObjectDisposedException` from `RTCDataChannel`/`RTCPeerConnection` members such as `ReadyState`, `Send` and `Close`. Don't rely on a goodbye message sent at quit reaching the peer; the server has to detect the drop itself.
- **Reason:** in players, `Context.Init` subscribes `Application.quitting` → `WebRTC.DisposeInternal()`, which disposes every object in its table, possibly before our handlers run. The Editor subscribes only `EditorApplication.quitting`, so play mode never shows it.
- **Example:** `HalfRemoteMatchConnectClient.Disconnect` threw at quit from `WebRtcDataChannel.Send` → `ReadyState` → `GetSelfOrThrow()`, skipping "Disconnected by client" (R5, 2026-10-19).
- **Time scope:** If com.unity.webrtc stops disposing on `Application.quitting`, remove this.

### In the Editor, Application.runInBackground is the project's Player setting
- **Rule:** setting `Application.runInBackground` in the Editor (also during play mode) changes `PlayerSettings.runInBackground`, which can be saved into `ProjectSettings.asset`. Say so wherever runtime code changes it.
- **Reason:** the two properties mirror each other in the Editor; it isn't a play-mode-only override.
- **Example:** `eval` setting `Application.runInBackground = false` made `PlayerSettings.runInBackground` read false at once (2026-10-19). Half-remote servers and clients enable it and warn (user decision: no restore). Clients need it too: unfocused Multiplayer Play Mode virtual players otherwise stop updating and time out connecting (2026-11-03).
- **Time scope:** If Unity separates the two in the Editor, remove this.

### BuildPlayer with a Server subtarget leaves the Editor's standalone subtarget on Server
- **Rule:** a build helper that passes `BuildPlayerOptions.subtarget` must save `EditorUserBuildSettings.standaloneBuildSubtarget` before `BuildPipeline.BuildPlayer` and restore it in `finally`.
- **Reason:** on 6000.3 `BuildPlayer` writes the subtarget into the Editor settings even when the build fails, so the next standalone player build becomes a Server build.
- **Example:** a scratch batchmode check logged `start=Player`, `raw … after=Server`, and `BuildServerLinux … after=Player` once `BuildTools.BuildServer` restored it (R3, 2026-10-19).
- **Time scope:** If Unity stops persisting the subtarget from `BuildPlayerOptions`, remove this.

### Unity 6.5+ reports all scripts of a recompiled assembly again
- **Rule:** an `AssetPostprocessor` that calls `CompilationPipeline.RequestScriptCompilation` for some scripts in `importedAssets` must, when it requests, mark **every** source file of the watched assemblies as requested (path plus write time in `SessionState`, from `CompilationPipeline.GetAssemblies`, as `Editor/Weaving/Weaver.cs` does), and skip reports of only marked versions. Marking just the reported scripts isn't enough. `didDomainReload` can't tell the two cases apart.
- **Reason:** after the domain reload that follows the requested compile, 6000.5 and 6000.6 call `OnPostprocessAllAssets` again with all unchanged scripts of those assemblies (6000.4 doesn't), not only the changed ones, so each request starts a second clean compile. `didDomainReload` is true on the first, real import too. `-runTests` then runs the tests while that second compile is in progress, so `EditorApplication.isCompiling` is true.
- **Example:** on MR !604, the 6000.5/6000.6 CI jobs failed `RefusedLaunchIsRecordedAsFailed` with `ELYMPICS_COMPILING` until Weaver skipped repeat reports (2026-10-23). The v0.29.1 version bump changed only `Editor/Weaving/AssemblyInfo.cs`; the re-report listed the 12 other weaving scripts, so the 6000.5 job failed again on main until Weaver marked all sources (MR !615). Two "Requested through public api" log lines in one run are the symptom.
- **Time scope:** If Unity stops re-reporting the scripts, or Weaver no longer requests compiles, remove this.

### Method names start with a verb
- **Rule:** name methods, local functions and factory helpers (tests included) with a verb: `CreatePlayer(...)`, not `Player(...)`, even when a noun would read better as data in an initializer.
- **Reason:** the codebase follows it (`CreateStartedScore`, `CreateActivePlayers`, `CreateParameterLauncher`). A noun-named method reads like a type or property.
- **Example:** the test helper `Player(...)` in `Tests/Editor/UnityCli/TestPlayCommands.cs` was renamed to `CreatePlayer(...)` (2026-11-02).
- **Time scope:** Permanent, unless the maintainer changes the naming convention.

### BuildReport roles: precompiled plugin DLLs are ManagedLibrary, BCL is DependentManagedLibrary
- **Rule:** to get a player build's script assemblies from a `BuildReport` (as the build-only stripping check does), filter `CommonRoles.managedLibrary`. That covers the asmdef assemblies and precompiled plugin DLLs alike. BCL DLLs are `DependentManagedLibrary` and engine modules are `ManagedEngineAPI`. Read each file from its reported path.
- **Reason:** `CommonRoles.managedLibrary` is documented as "compiled script code", which suggests precompiled plugins might land under `dependentManagedLibrary` and go unchecked. In a real build they don't.
- **Example:** in a Windows Mono dev build on 6000.3.10f1 (2026-12-03), `Managed/` held 135 DLLs. 30 of them were `ManagedLibrary`, including the precompiled `Elympics.Google.Protobuf.dll` (no `.pdb`). `mscorlib.dll` was `DependentManagedLibrary`, and `UnityEngine.CoreModule.dll` was `ManagedEngineAPI`. All 30 were in one folder. `BuildReport.GetLatestReport()` in `script eval` shows the roles.
- **Time scope:** Re-check if a Unity upgrade changes `CommonRoles`, or on a platform not yet checked (Android, iOS).

## API and compatibility

### Shipped [PublicAPI]: add a sibling (inactive until 1.0.0)
- **Rule:** from 1.0.0 on, don't refactor or change a `[PublicAPI]` method to share code with a new one. Add a sibling method, accept the duplication, and prove the original is untouched (`git diff --stat` shows insertions only). Below 1.0.0, refactoring is allowed.
- **Reason:** these methods are the documented surface games call, for example via `-executeMethod`, and nothing in this repo tests that path.
- **Example:** a new entry point that needs most of an existing `-executeMethod` entry point gets its own method next to it.
- **Time scope:** Inactive below 1.0.0. At 1.0.0 or above, remove the "inactive" note.

### Breaking changes are allowed before 1.0.0; ask before designing for compatibility
- **Rule:** removing or renaming public API or serialized members doesn't need an `[Obsolete]` cycle or a migration. It must increase the minor version number, never only the patch (for example `0.27.x` → `0.28.0`). Document the change in the release notes. When a compatibility hazard comes up, ask whether compatibility is required before engineering for it.
- **Reason:** the SDK is pre-1.0, and releases on this track are breaking anyway. Below 1.0.0, the minor number is what signals a breaking change to consumers, so a breaking patch release would reach games that only expect fixes.
- **Example:** `Runtime/Communication/Respect` was deleted without deprecation. Removing a serialized enum member renumbers the values in existing `ElympicsGameConfig.asset` files. The decision was a release-note reminder, not pinned enum values plus an `OnValidate` migration.
- **Time scope:** If the version is 1.0.0 or above, remove this.

### com.unity.pipeline is optional, 1.0 or newer; never a package dependency
- **Rule:** don't list `com.unity.pipeline` in `package.json` (SDK or PlayPad). The CLI assemblies (`Elympics.Editor.UnityCli`, `ElympicsPlayPad.Editor.UnityCli`) compile only with `ELYMPICS_UNITY_PIPELINE`, a `versionDefines` entry for `com.unity.pipeline` `1.0.0` plus a matching `defineConstraints`. Assemblies that use them (the two Editor test assemblies) get the same version define and wrap their CLI files in `#if ELYMPICS_UNITY_PIPELINE`. CI testing projects list pipeline in their manifest so the CLI tests run. `[CliCommand]`/`[CliArg]` come from `Unity.Pipeline.Attributes`. Fix hints name built-in commands by their 1.0 grouped names (`scene add_to_build`, `scene open --path`, `scene save`, `editor save_all`, `console get --level error`, `script recompile`). Verify a command through the `unity command` listing, never by running a command that changes state.
- **Reason:** Unity 6's Package Manager treats a package's dependency version as a minimum ("Requested version X overridden by minimum version Y" in `upm.log`): a project manifest pin of 0.7 still resolved 0.8, so a dependency forces its version on every game. From 0.29.0 to 0.30.0 the SDK listed pipeline 0.8 as a dependency; on 2026-12-03 the user made it optional again with 1.0 as the minimum. 1.0 groups the built-in commands (`script`, `test`, `scene`, `console`, `build`, …). Games that got pipeline only through the SDK lose it when they update, so the release notes must tell them to add it to their own manifest. Pipeline has no `dry_run` for custom commands.
- **Example:** after updating the host to 0.8, a PlayPad CLI command file failed with `CS0246 CliCommandAttribute` until the asmdef referenced `Unity.Pipeline.Attributes`. The 1.0 update needed no API change in our commands, only the hint names and the NSubstitute fix (see "Vendored test DLLs are explicitly referenced"). The gated-out side was checked by setting the version define's expression to `99.0.0` and recompiling in the Editor: no errors, CLI assemblies absent.
- **Time scope:** If the SDK ever needs pipeline at runtime or outside the CLI assemblies, revisit.

### The old elympics_* CLI names are deprecated aliases until the plugin's SDK floor moves
- **Rule:** SDK commands live in the `elympics` group (`elympics launch`); `[CliCommand]` takes `ElympicsCliNames.Group`. `ElympicsDeprecatedCliAliases` registers each one again under its old global name (`elympics_launch`) on every domain reload. Name only the grouped form in fixes, descriptions and docs. Rename or remove a command only together with its alias, in a minor release.
- **Reason:** the elympics-unity plugin's skills and hooks call the commands by name, and `update-elympics-packages` moves games to the newest SDK tag before the plugin switches names. Without the aliases, a rename would break those games first.
- **Example:** the rename to the `elympics` group (after 0.31.0) kept all 16 old names working; `unity command global` lists them with "Deprecated: use `elympics …` instead."
- **Time scope:** If the elympics-unity plugin's SDK floor reaches the first release with the `elympics` group, delete `ElympicsDeprecatedCliAliases.cs` (and its `.meta`) and this entry.

## Verification

### dotnet format is not a compile check
- **Rule:** never cite a `dotnet format` exit code as proof that code compiles.
- **Reason:** it checks style only.
- **Example:** it exited 0 on a file that the compiler rejected with six errors (CS0201, CS0019, CS0029).
- **Time scope:** If the CI style check stops using `dotnet format`, remove this.

### dotnet format --include must match files inside the host project
- **Rule:** pass `--include` as file paths (e.g. the output of `git diff --name-only origin/develop...HEAD -- '*.cs'`, prefixed with the package path, run on the host `.sln`), a folder with a trailing `/`, or a glob. If the package lives outside the host project's directory (a `file:` reference to a sibling dir), no `--include` form matches it: run on the whole csproj and filter the output by file. Prove a new invocation works by adding a known violation and seeing exit 2.
- **Reason:** an `--include` that matches no files (a folder without a trailing slash, or any path outside the host project dir) checks nothing, and `dotnet format` then exits 0 silently.
- **Example:** on 2026-10-30, `--include …/Runtime/Util/Parameters` exited 0 while CI's `verify-formatting` failed twice on files in that folder (IDE0059, IDE0005); `…/Parameters/` exited 2. On MR !612 (2026-11-02), with the package in a sibling dir, a file flagged 19 times by the whole-csproj run gave no warnings with any `--include` form (relative, absolute, `folder/`, glob).
- **Time scope:** If `dotnet format` starts failing on an `--include` that matches nothing, remove this.

### IDE0010 fails CI on switch statements over enums, even with a default arm
- **Rule:** a `switch` statement over an enum (or a Cecil `Code`) needs every case **and** a `default:` arm: either one missing is flagged. Prefer a switch expression (its IDE0072 is only a suggestion) or an `if` chain.
- **Reason:** `.editorconfig` raises IDE0010 to a warning, so `--severity warn` fails `verify-formatting`, and the compiler says nothing.
- **Example:** on 2026-11-06, seven IDE0010 warnings in the build-only weaver (`switch (instruction.OpCode.Code)` with `default: return false;`, and `switch (type.MetadataType)`) became switch expressions.
- **Time scope:** If `.editorconfig` lowers IDE0010 below warning, remove this.

### Unity's NUnit has no Has.One
- **Rule:** write `Has.Exactly(1).Matches(...)` / `Has.Exactly(1).EqualTo(...)`, not `Has.One`.
- **Reason:** the Test Framework ships NUnit 3.5-based `nunit.framework`, which predates `Has.One`; it fails with CS0117 in Unity only.
- **Example:** nine `Has.One` asserts in `Tests/Editor/BuildOnly/` failed to compile on 2026-11-06.
- **Time scope:** If `com.unity.test-framework` moves to an NUnit with `Has.One`, remove this.

### Run dotnet format on CI's SDK version
- **Rule:** run the formatting check with the SDK major in `.gitlab-ci.yml` (`DOTNET_VERSION`): put a temporary `global.json` (`{"sdk":{"version":"<installed 8.0.x>","rollForward":"disable"}}`) in the host dir, run, then delete it. The `dotnet-install` zip of SDK 8.0.428 lacks the `BuildHost-net472` exe that `dotnet format` needs for Unity's csprojs, so it fails; SDK 10's build host copied in made it hang for over 10 minutes. For a `UnityEngine.Object`, satisfy IDE0029 with Unity's bool operator (`x ? x : y`), not `??`, which skips the destroyed-object check.
- **Reason:** newer SDKs report a different rule set: SDK 10 missed IDE0029 on `x != null ? x : y` and flagged an IDE0032 that SDK 8 doesn't.
- **Example (2026-11-17):** `verify-formatting` failed on two `prefabRegistry != null ? prefabRegistry : …` lines that passed locally on SDK 10; the bool-operator fix passed with SDK 8 pinned.
- **Time scope:** If CI's `DOTNET_VERSION` changes, update the version; if local and CI SDKs report the same rules, remove this.

### Compile and test evidence
- **Rule:** compile with the redirected `dotnet build` from the host project dir (see CLAUDE.md), never a plain one. For tests:
  - Drive the running Editor with the Unity CLI (`unity command`; this package depends on `com.unity.pipeline`). See "Driving the Editor through the pipeline CLI".
  - If a Unity license seat is free, batchmode `-runTests` also works.
  - If neither works, ask the user to run Test Runner in the open Editor, and read the evidence yourself:
    - `<host>/Library/ScriptAssemblies/Elympics.Editor{,.Tests}.dll`: the mtime advances only on a successful compile.
    - `Editor.log` (Windows: `%LOCALAPPDATA%/Unity/Editor/Editor.log`) accumulates across sessions and Editor instances. Compare the byte offset of a match against the file size before trusting it.
    - `TestResults.xml` is written to `<LocalLow>/<companyName>/<productName>/` (Windows: `%USERPROFILE%/AppData/LocalLow/…`), using the names in the host's `ProjectSettings/ProjectSettings.asset`. Parse `total`/`passed`/`failed`/`result` on `<test-run>` and `result` on each `<test-case>`.
- **Reason:** a plain `dotnet build` writes into the `obj/`/`bin/` dirs Unity owns. Batchmode dies without a free license seat, and seats are usually held by the open Editor. It would also hit the `Library` lock.
- **Example:** `-runTests` fails with `BatchMode: Unity has not been activated with a valid License` before compiling anything.
- **Time scope:** If this package drops its `com.unity.pipeline` dependency, rewrite the test part.

### Generated csprojs follow the Editor's build target
- **Rule:** before trusting a redirected `dotnet build`, check the platform defines in the host's generated csproj (`<DefineConstants>`). If it has `UNITY_WEBGL` (or another player platform), also compile with that platform's defines swapped for the other platform, so both sides of every `#if` build. Build the references normally first and rebuild only the Elympics projects with `-p:DefineConstants=…` (semicolons escaped as `%3B`) and `-p:BuildProjectReferences=false`. A global define override also replaces the defines of vendored projects such as UniTask. Tests that depend on a platform define should take the capability as input (like `ElympicsLaunchPlatform`), not read the define.
- **Reason:** Unity generates the csprojs, and runs Editor tests, with the active build target's defines. With WebGL selected, `UNITY_WEBGL` is defined in the Editor, so the `#else` branches are never compiled by a plain redirected build, and Editor tests take the WebGL paths.
- **Example:** a `#if UNITY_WEBGL` TCP/UDP guard made two validation tests fail in the Editor, whose build target was WebGL. A global `DefineConstants` override then broke UniTask's `UnityWebRequest` extensions (CS8209/CS0246 in its `UnityWebRequest` extension files).
- **Time scope:** If CI or the host project stops generating csprojs per build target, rewrite this.

### Regenerate stale host csprojs before running mpc or a redirected build
- **Rule:** after adding, renaming or moving source files, regenerate the host's csprojs before running `mpc -i Elympics.csproj` or a redirected `dotnet build`, then check that the new file is listed in the csproj. When the host's external code editor isn't Rider or Visual Studio, `CodeEditor.CurrentEditor.SyncAll()` does nothing; call `Packages.Rider.Editor.RiderScriptEditor.SyncSolution` through reflection in a pipeline `eval` instead (the Rider package is installed in the host).
- **Reason:** both tools read the file list from the generated csproj, which Unity rewrites only when a supported IDE asks. A stale csproj makes mpc silently skip the new `[MessagePackObject]` types, so the generated code looks valid but misses formatters.
- **Example (2026-11-03):** with `DefaultExternalCodeEditor` set, mpc missed `ElympicsReadyMessage` until `RiderScriptEditor.SyncSolution` ran.
- **Time scope:** If the host stops using generated csprojs, or Unity syncs them regardless of the external editor, remove this.

### Imported sample copies in the host break the compile after an API rename
- **Rule:** after renaming public API used by `Samples~`, grep the host's `Assets/Samples/` (SDK) and `Assets/PlayPadSamples/` (PlayPad) for the old names. Before overwriting a copy with the new sample, make sure it is an unmodified copy of the old sample, and tell the developer.
- **Reason:** Package Manager imports samples as plain copies under `Assets/`, which never update. The repo builds cleanly, but the host Editor reports compile errors from a copy outside the repo.
- **Example (2026-11-03):** after the match start → game start rename, the host's `Assets/Samples/ButtonClicker/Scripts/HelloWorldController.cs` still used `IsMatchStarted` and blocked the Editor compile.
- **Time scope:** Permanent while samples ship in `Samples~`.

### The host Editor may be on the Dedicated Server sub-target
- **Rule:** before changing scripting defines in an Editor, check `EditorUserBuildSettings.standaloneBuildSubtarget`. With `Server`, set them on `NamedBuildTarget.Server`; `NamedBuildTarget.Standalone` has no effect on the compile. Check what the compiler gets with `CompilationPipeline.GetAssemblies(...).defines`.
- **Reason:** the Editor compiles with the defines of its active (sub)target. A define set on the wrong target is stored and returned by `GetScriptingDefineSymbols`, so it looks applied.
- **Example:** `ELYMPICS_LAZY_WEBRTC_CONTEXT` on Standalone left `EditorWebRtcContext` out of `Elympics.WebRtc.Other.dll` in the host (active target StandaloneLinux64, sub-target Server); on `NamedBuildTarget.Server` it compiled in. CI's `set_scripting_defines.sh` writes Standalone, Server and WebGL.
- **Time scope:** If the host project stops using the Server sub-target, keep only the general rule.

### Project Auditor skips assemblies it can't compile; keep test-only DLLs Editor-only
- **Rule:** keep DLLs that only tests use (NSubstitute) enabled for the Editor only, never for player platforms. Before trusting a Project Auditor result or baseline, prove the target assemblies were analyzed: grep the run's log for `error CS`, and when in doubt add a canary (e.g. a mutable public static) to a scratch copy and check it shows up.
- **Reason:** the auditor recompiles each player assembly with `AssemblyBuilder`, which references every precompiled DLL compatible with the target platform, whatever its Auto Reference setting. NSubstitute 3.0 bundles its own `ValueTask<T>`, so MessagePack and UniTask failed with CS0433, and every assembly built on them was skipped without an error or a failed run. Enabled for Standalone, the DLL was also copied into games' player builds (`Game_Data/Managed/NSubstitute.dll`).
- **Example:** with the DLL enabled for Standalone, the Elympics audit found 10 issues (only small assemblies such as `Elympics.Core`) and PlayPad 0 even with a canary; Editor-only, 78 and 35, with the tests present. Turning off Auto Reference alone didn't help.
- **Time scope:** If the tests stop vendoring NSubstitute, or Project Auditor stops referencing unrelated precompiled DLLs, shorten this to the canary check.

### The running Editor caches EditorPrefs
- **Rule:** to force Editor state for a manual test (e.g. a different preference value), make a temporary, uncommitted code change inside the Editor, then revert it. Don't write EditorPrefs from outside Unity.
- **Reason:** an open Editor caches EditorPrefs in memory, so an external registry write isn't seen, and the test silently checks nothing.
- **Example:** changing a preference value in the registry left the Editor using its cached value, so the test silently checked the old state. A temporary code change inside the Editor forced the state instead.
- **Time scope:** If Unity stops caching EditorPrefs per process, remove this.

### Test Runner window runs write TestResults.xml only through the performance package
- **Rule:** when reading Editor test results from `TestResults.xml` in `Application.persistentDataPath`, make sure the host has `com.unity.test-framework.performance`. Check the file's `start-time` before trusting it.
- **Reason:** Test Framework 1.4.x saves results to a file only in command-line runs. The file after a window run comes from the performance package's `PerformanceTestRunSaver`. Without it, a window run leaves the previous file, and a watcher never fires.
- **Example:** removing `com.unity.entities` from the host also removed the performance package it pulled in, so a PlayMode run left no file, until the package was added directly.
- **Time scope:** If the host adds its own results-saving callback or the Test Framework saves window runs, remove this.

### WebGL linked assemblies: read the build, not ScriptingAssemblies.json
- **Rule:** to see which assemblies a WebGL build linked, read `Library/Bee/artifacts/WebGL/ManagedStripped` right after that build, or the `.dll` names in the IL2CPP `global-metadata.dat` packed in the build's `.data`. `ScriptingAssemblies.json` lists the assemblies before linking.
- **Reason:** `ManagedStripped` is overwritten by the next build, and `ScriptingAssemblies.json` makes stripped assemblies look linked.
- **Example:** `ScriptingAssemblies.json` listed 159 assemblies, including Nethereum and Newtonsoft. The metadata's string table matched `ManagedStripped` exactly, at 72 = 72.
- **Time scope:** If the WebGL build format changes (e.g. a newer Unity's data packing), recheck this.

### Domain reload off keeps NUnit ValueSource objects between runs
- **Rule:** tests must not mutate objects that come from `[ValueSource]`/`[TestCaseSource]`. Pass kinds or factories and create the object inside the test.
- **Reason:** NUnit builds those objects once per test tree, and with Enter Play Mode Options (Domain Reload disabled; the default for new 6.6+ projects and the CI `test:playmode:no-domain-reload` job) the tree outlives a play session.
- **Example:** `TestParameter` failed 4 cases on the second run until each case created its own `Parameter`.
- **Time scope:** Permanent while the tests use NUnit sources.

### Unity's Mono HttpListener can't accept WebSockets
- **Rule:** test WebSocket clients against a `TcpListener` echo server that does the RFC 6455 handshake itself and wraps the stream with `WebSocket.CreateFromStream`.
- **Reason:** `HttpListenerContext.AcceptWebSocketAsync` throws NotImplementedException in Unity's Mono, so the client's `ConnectAsync` waits forever without an error.
- **Example:** `TestNativeWebSocket` in PlayPad.
- **Time scope:** If tests run on CoreCLR Unity, `HttpListener` may work; recheck.

### Scratch Editors share the machine-wide endpoint EditorPrefs
- **Rule:** the Elympics endpoint preferences (`Elympics.Environment`, `Elympics.CustomApi`, `Elympics.CustomLobby`, `Elympics.CustomGameServers`, `Elympics.CustomPlatform`) are one set per machine, shared by every Editor of every project, including scratch hosts, batchmode runs and Multiplayer Play Mode virtual players. No script or test writes them. Tests point the code at a fake with `ElympicsEndpoints.SetTestOverride` (and `ClearTestOverride`) or replace `ReadEditorPreference`. A manual run that needs another cluster passes the `ELYMPICS_API`/`ELYMPICS_LOBBY`/`ELYMPICS_GS`/`ELYMPICS_PLATFORM` parameters to that process only.
- **Reason:** a write from a scratch Editor changes the developer's own Editor on its next Editor start, and the developer's next play session then talks to whatever cluster the script chose. Staging is reachable only on the company VPN, so a stray Staging value also looks like an outage.
- **Example:** on Windows these keys sit in the user's registry hive for Unity, not in the project, so a scratch host reads the developer's values and a `Custom` environment with a dead URL set there would break the developer's region lookup too.
- **Time scope:** If the endpoint preferences become per-project (or stop being EditorPrefs), rewrite this.

### Editor API tests that can reach the backend need EditorApiScope
- **Rule:** any Editor test whose code under test could send an `ElympicsEditorApi` request, even only when a check it tests regresses, runs inside `EditorApiScope` with a `FakeTransport` (`Tests/Editor/EditorApiFakes.cs`).
- **Reason:** `CliAssert.ThrowsAsync` and other `[Test]` helpers block the main thread on the task. The real transport completes `UnityWebRequest`s only on the Editor's player loop, so the wait deadlocks and freezes the Editor. The Test Runner's timeout doesn't unfreeze it, so the Editor has to be killed. Without the fakes, the test also reaches the real backend.
- **Example:** on 2026-10-26, a CLI test without the fakes froze the Editor once the check it guards was undone: the command went on to send a real request.
- **Time scope:** If the real transport stops depending on the player loop, or tests stop blocking on tasks, remove this.

### Driving the Editor through the pipeline CLI
- **Rule:** pipeline 1.0 groups the built-in commands: `unity command <group> <name>` (`unity command` lists the groups; the Elympics commands are in `elympics`, e.g. `unity command elympics launch`, with deprecated `global` aliases `elympics_<name>`; the PlayPad commands are in `global`). Put `command`'s own flags (`--result-only`, `--timeout <s>`) right after `command` and before the group (`unity command --result-only --timeout 300 test run …`). New files only appear after `script eval "UnityEditor.AssetDatabase.Refresh(); return 1;"` (then `script recompile` and poll `script recompile_status` until `status: completed`). `test run --filter` takes one `testName` prefix (namespace or class), not a regex or `|` alternation; `--filter-type` also takes `assembly` or `category`. PlayMode tests need `--async-tests true` and polling `test status`. Output is a text table by default; count the `Passed`/`Failed` rows. When compile errors already exist and `script recompile` refuses, use `CompilationPipeline.RequestScriptCompilation` via `script eval` or a window minimize/restore. Keep `script eval` work under ~5 s and reach internal types through reflection; for longer work use `script run --file <cs outside Assets> --entry Class.Method`, or schedule it with `EditorApplication.delayCall` and write the result to a file to poll. Before `build run --target X`, run `build.target switch --target X --confirm true` (poll `build.target switch_status`). Array arguments take JSON (`--scenes '["Assets/A.unity"]'`). Always set `UNITY_PROJECT_PATH` (or `--project-path`) on every call: discovery fails with more than one Editor open, and also when Unity Hub started the Editor (`-projectpath` in lowercase), even though the server is running. Treat a test run as evidence only when it reports more than 0 tests. Before a PlayMode `test run`, make sure the compile succeeded: run `script recompile` and read `console get --level error`, or check that `Library/ScriptAssemblies/<assembly>.dll` is newer than your edit. A `script recompile_status` of `completed` without errors can be left over from an earlier compile. If `test status` stays `running` while `EditorApplication.isPlaying` is false (check with `script eval`), the run never started: read `console get`, fix the errors and start it again. While a pipeline update fails to compile, the Editor keeps serving the previous version's commands.
- **Reason:** flags after `command` are passed to the command as parameters. `eval` runs on the main thread with a 5000 ms limit and compiles against public API only. Synchronous pipeline commands (`run_script` included) are cut off after 30 s regardless of `--timeout_ms`, and the work then never completes.
- **Example:** `unity command run_tests --mode EditMode --no-banner --json` echoed `no-banner` and `json` back among the command's parameters. A `build --target WebGL` from a Linux-active Editor compiled without `UnityEngine.WebGLModule` and failed with CS0103 `WebGLInput` in PlayPad, which builds fine after a switch.
- **Example (2026-10-19):** `unity --result-only command …` and `unity --timeout 120 command …` failed with "unknown option"; a synchronous PlayMode `run_tests` returned "entering play mode triggers a domain reload that drops the request".
- **Example (2026-10-23):** with a second project's Editor open, every call failed with a list of candidate projects. A wrapper script still exited 0, with null compile and test results, so a run that tested nothing looked like a pass.
- **Example (2026-10-27):** with one Hub-launched Editor (CLI 1.0.0-beta.13, pipeline 0.8.0-exp.1), `unity status` and `unity pipeline list` listed nothing, although `Library/Pipeline/.unity-pipeline-port` was fresh and the server was listening on 7800. With `UNITY_PROJECT_PATH` set, `run_tests` worked.
- **Example (2026-11-03):** a new test file failed to compile (CS0103). The Editor refused to enter play mode ("All compiler errors have to be fixed before you can enter playmode!"), yet `run_tests` reported "started" and `test_status` said `running` for over 25 minutes, while `recompile_status` still showed the earlier clean compile. These are `com.unity.pipeline` commands, so the SDK can't fix this.
- **Example (2026-10-30):** an EditMode `run_tests` left `test_status` showing the earlier PlayMode run. `unity --json command --timeout 120 run_tests …` printed the per-test results.
- **Time scope:** If the pipeline CLI changes its argument handling or limits, update this.

### A background Editor runs no EditorApplication.delayCall until its window is activated
- **Rule:** in an Editor started in the background (e.g. `unity open` while you work elsewhere), expect nothing queued on `EditorApplication.delayCall` to run in Edit mode until its window has been activated: the prefab registry collector, `elympics launch`, `run_script` work scheduled that way. Activate it once by minimizing and restoring the window (the elympics-unity plugin's `focus-unity-editor` `focus-editor.mjs`), then check again. To see what's stuck, read the `delayCall` field through reflection in `eval` and list its invocation list.
- **Reason:** `EditorApplication.update` keeps ticking (~20 times a second), so the Editor looks alive, but the delay functions aren't called. Neither `RepaintAllViews` nor `unity command editor_focus` (it hands focus straight back) drained the queue; one minimize/restore drained all of it. Play mode runs them.
- **Example (2026-11-18, 6000.3.10f1):** a freshly opened scratch Editor still held its whole startup queue (toolbar and shortcut setup, `SearchInit.IndexationOnStartup`, a probe) after minutes. A deleted prefab registry stayed missing with `PrefabRegistryCollector.RunScheduledUpdate` queued until a window restore rebuilt it. In an earlier session of that Editor, a launch stayed `pending` until it was repeated in Play mode, and a Unity Search `ArgumentOutOfRangeException` from `IndexationOnStartup` looked like the cause; it didn't reproduce over 14 domain reloads in a fresh session.
- **Time scope:** If Unity runs delay functions in unactivated Editors, remove this.

### Driving Multiplayer Play Mode virtual players
- **Rule:** each virtual player runs its own pipeline server. Reach it with `UNITY_PROJECT_PATH=<host>/Library/VP/<id>` (ids in `Library/VP/SystemData.json`); `eval` works there, e.g. to call a sample's click handler or set `EditorApplication.isPlaying = false` so a client leaves. Find a virtual player's log with `eval` returning `Application.consoleLogPath`: `Library/VP/<id>/Logs/Editor.log` by default, `<path>-<id>.txt` when the main Editor was started with `-logFile <path>`. Half-remote servers and clients turn Run In Background on themselves (with a warning), so nothing needs saving in the host first. If `elympics set_virtual_players` just started them, relaunch once they have booted.
- **Reason:** an unfocused virtual player with Run In Background off stops updating, and its client times out ("Could not connect to the game server"). The SDK first turned the setting on only for half-remote servers, and MPPM copies the host's saved project settings to the virtual players on every play, so setting it inside a virtual player is lost on the next launch. Virtual players started cold finish booting after the main Editor has entered play mode and miss that session. An unfocused main Editor can also hold a launch's domain reload ("Reloading" popups) until it gets focus.
- **Example (2026-11-03):** a ButtonClicker half-remote launch had Player 2 at frame 2 with `runInBackground=False` and Player 3 not playing. Setting it in Player 2 alone was reverted on relaunch; after saving it in the host, Player 2 joined, its `OnClick` via `eval` marked it ready, and the game started 30 ticks later. Two later launches still timed out creating the WebRTC offer; retrying the offer (!619) fixed that. With clients turning the setting on too and the host's setting off, Player 2 joined after one offer retry, and the leave → 10 s grace → end run passed.
- **Time scope:** If MPPM keeps virtual players running unfocused, or the SDK stops changing Run In Background, update this.

### CI: an il2cpp step that ends in "Killed" ran out of memory; retry the job
- **Rule:** when a WebGL `build:sample` job fails in `IL2CPP_CodeGen` with `Killed` and `ExitCode 137`, it's the runner's memory, not the code. `unity_editor.sh` turns it into exit 75, which CI retries once; if the retry fails the same way too, retry it by hand before you look at the code.
- **Reason:** exit code 137 is SIGKILL: the runner's out-of-memory killer stopped `il2cpp --convert-to-cpp`. It isn't a compile or conversion error, and the log shows no other error. Unity itself exits with 1 then, so before exit 75 no automatic retry caught it. Two il2cpp builds on one autoscaler instance at once are the usual cause (PlayPad's kept-lobby build waits for the plain WebGL build).
- **Example:** `build:sample: [WebGL, webgl-3]` in pipeline 181796 (2026-12-03) failed this way after about 80 s of IL2CPP_CodeGen. A retry with no changes passed. Between 2026-11-14 and 2026-12-14 this happened 17 times (15 in PlayPad), always to a 6000.3 WebGL build sharing its instance with other Unity jobs.
- **Time scope:** If the WebGL runners get more memory and this stops happening, remove this.

### A newer Unity Editor rewrites package sources
- **Rule:** after opening the host in a newer Unity version, check `git status` inside both packages before committing anything, and review what the Script Updater changed.
- **Reason:** embedded packages are writable, so the API Updater rewrites obsolete calls in them on import without asking. The edits are usually right but incomplete (it skips APIs without a 1:1 replacement).
- **Example:** opening the host in 6000.3 rewrote `velocity`/`drag`/`angularDrag` in both Rigidbody synchronizers but left `Rigidbody2D.isKinematic`, which needed `bodyType` by hand.
- **Time scope:** Permanent; relevant at every minimum-version raise (next: 6.7 LTS).

## Configuration

### The active game is availableGames[0]; duplicate game IDs resolve to the first entry
- **Rule:** the launcher, the Editor tools and PlayPad use `ElympicsConfig.availableGames[0]` as the active game. When several entries share a game ID, a launch by that ID picks the first.
- **Reason:** the legacy `currentGame` index was removed. With duplicate IDs, the list order silently decides which gameplay scene loads.
- **Example:** two sample configs shared one game ID, and reordering `availableGames` switched which sample's gameplay scene a launch loaded.
- **Time scope:** If `ElympicsConfig` gets an explicit active-game field again, rewrite this.

## Git

### Pre-edit baseline via git show, never git stash; snapshot unstaged work before editing
- **Rule:** get old file content with `git show :path` (index) or `git show HEAD:path` (commit) into a scratch dir. Before editing a file that has unstaged changes, copy it.
- **Reason:** the working tree is often fully staged with unstaged edits on top. `git stash push --keep-index` followed by `git stash pop` then conflicts and writes conflict markers into sources. Unstaged work has no git copy, so `git checkout -- <file>` destroys it along with your edit.
- **Example:** a stash pop left `UU` conflicts in two edited files. Recovery was `git checkout stash@{0} -- <paths>` for the working tree, then `git reset stash@{0}^2 -- <paths>` for the index.

### New CI scripts need git's executable bit
- **Rule:** after adding a `.sh` that CI runs as `./script.sh`, set `git update-index --chmod=+x <file>` and check `git ls-files -s` shows `100755`.
- **Reason:** on Windows `chmod +x` doesn't reach git (`core.filemode` is off), so the file lands as `100644` and the Linux CI job fails with "permission denied".
- **Example:** `build_sample.sh`, `disable_domain_reload.sh` and PlayPad's copied `check_js.sh` all needed it.
- **Time scope:** Permanent while CI runs on Linux and development happens on Windows.

### Ignore git's "LF will be replaced by CRLF" warning
- **Rule:** ignore the warning at `git add`/`git commit`. Don't check or fix line endings because of it.
- **Reason:** `.gitattributes` sets `* text=auto` and `*.sh text eol=lf`, so git normalizes line endings in the repo (LF) itself. The warning is only about checkout with the local `core.autocrlf=true`, and it doesn't affect what gets committed.
- **Example:** the warning appeared after a `sed -i` on `TestPlayCommands.cs`; the commit held only the intended lines (2026-11-02).
- **Time scope:** If `.gitattributes` stops normalizing line endings, remove this.
