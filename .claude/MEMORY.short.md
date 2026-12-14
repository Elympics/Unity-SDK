# Shared agent memory (short)

Generated from `MEMORY.md`; don't edit by hand. Details, reasons, examples and time scopes: `MEMORY.md`.

## Code
- **Handshake TCS before connecting; WebRtcConfig from Default:** never a bare `new WebRtcConfig { … }`.
- **Open data channel ≠ peer listening:** wait for one reply over the channel before sending a join.
- **UITK Bind() discards earlier .value writes:** write the serialized property or use `OnValidate`.
- **MPPM CurrentPlayer throws without the package:** read it only via `PlayModeInstance` (`ELYMPICS_MPPM`).
- **MPPM virtual players run the main Editor's scenes:** load the needed scene yourself.
- **Vendored BCL DLLs:** need the plugin define constraint `!UNITY_6000_5_OR_NEWER`.
- **Vendored test DLLs are explicitly referenced:** `isExplicitlyReferenced: 1`, or e.g. NSubstitute breaks other packages.
- **com.unity.webrtc threads in every Editor:** `ELYMPICS_LAZY_WEBRTC_CONTEXT`; `EnsureInitialized()`; tests dispose once per fixture after a 0.5 s drain.
- **WebGL size:** optional engine-module components go in their own never-referenced assembly.
- **com.unity.webrtc disposes all on quit in players:** tolerate `ObjectDisposedException` at shutdown.
- **Method names start with a verb:** `CreatePlayer(...)`, not `Player(...)`, test helpers included.

## API and compatibility
- **com.unity.pipeline is optional, 1.0+:** never in `package.json`; CLI asms gated by `ELYMPICS_UNITY_PIPELINE`; verify by listing.
- **Old elympics_* CLI names are deprecated aliases:** name the grouped form (`elympics launch`); rename only with the alias.

## Verification
- **dotnet format --include:** file paths, `folder/` or a glob; nothing outside the host dir (use the csproj); no match exits 0.
- **IDE0010 fails CI:** enum switch statements need every case and `default:`; prefer switch expressions.
- **Unity's NUnit has no Has.One:** use `Has.Exactly(1)`.
- **dotnet format on CI's SDK (8):** pin it with a temporary host `global.json`; Unity objects: `x ? x : y`, not `??`.
- **Compile and test evidence:** redirected `dotnet build`; tests via `unity command`, batchmode, or the open Editor.
- **Generated csprojs follow the build target:** also compile the other side of each platform `#if`.
- **Stale host csprojs:** after adding files, regenerate them (Rider `SyncSolution` via `eval`) before mpc or `dotnet build`.
- **Host Editor may be on the Server sub-target:** check `standaloneBuildSubtarget` before setting defines.
- **Scratch Editors share endpoint EditorPrefs:** no script or test writes `Elympics.*` keys; use `SetTestOverride` or `ELYMPICS_*`.
- **Editor API tests need EditorApiScope:** fakes for any code that may hit the backend; real transport deadlocks blocking tests.
- **Pipeline CLI:** flags after `command`; `script eval` ~5 s; long work via `script run`; set `UNITY_PROJECT_PATH`; `--filter` is a prefix; tests > 0.
- **Background Editor runs no delayCall:** until its window is activated (minimize/restore); `update` still ticks.
- **MPPM virtual players:** own pipeline via `UNITY_PROJECT_PATH=<host>/Library/VP/<id>`; read logs via `Application.consoleLogPath`.

## Configuration
- **Active game is availableGames[0]:** duplicate game IDs resolve to the first entry.

## Git
- **Baseline via git show, never git stash:** copy files with unstaged changes before editing.
- **New CI scripts need git's executable bit:** `git update-index --chmod=+x`.
- **Ignore "LF will be replaced by CRLF":** `.gitattributes` normalizes line endings; don't check them.

## Situational (see MEMORY.md)
- runInBackground PlayerSetting
- BuildPlayer Server subtarget
- 6.5+ re-reports scripts
- BuildReport DLL roles
- Project Auditor skips asms
- Editor caches EditorPrefs
- Test Runner TestResults.xml
- WebGL linked assemblies
- Domain reload + ValueSource
- HttpListener no WebSockets
- CI il2cpp "Killed" is OOM
- New Editor rewrites sources
- Host sample copies on rename
