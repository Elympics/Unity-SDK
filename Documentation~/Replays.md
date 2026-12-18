# Replays

A recorded match plays back in the **client role**: the game runs its own client code, with the recorded inputs of the
chosen player in place of live input. The recorded server snapshots correct the simulation as they would in a real match,
so a deterministic game replays with no corrections. Nothing is sent anywhere, `IElympics.IsReplay` is `true`, and
`MatchInitialData.IsReplay` is `true` in `OnMatchJoined`.

The player to watch is picked by user ID, then by player index, then it is the lowest-numbered human player
(`SnapshotReplayLaunchData.UserId` and `.Player`). The replay's first tick, and the earliest a seek goes, is the first
snapshot the server sent to that player, so the game never predicts from state its live client didn't have. Files in
format 0.2.0 don't record that, so they start from the first recorded snapshot. Where the replay opens: see
"Opening tick" below.

In the Editor, the Replay Controller drives play, pause and seeking.

### Opening, input files and hosts

- **Opening tick.** A replay opens at the recorded game start tick (`SnapshotReplayData.GameStartTick`), or at the first
  tick when the file has none or the game never started in the recording (a start tick at or past the end). When it opens
  at the game start, earlier ticks stay reachable by seeking back. A replay from the launch mode parameter plays at once; a launch that asks to start paused (the internal `StartPaused` option) waits for a host to play it.
  The Editor's Replay Controller opens at the first tick, paused.
- **Splash screen.** In players, a launch mode parameter of `snapshotReplay` stops the Unity splash screen at once,
  before the first scene. Live games keep it.
- **Replay file URLs.** `blob:` URLs, such as a file a web page picked, load in WebGL builds only. For the other path
  forms, see [Launch data](MatchLauncher.md#launch-data).
- **Gzipped files.** The SDK doesn't decompress: `GZipStream` has failed on Unity WebGL with native-library errors. A
  file that starts with the gzip magic (`1F 8B`) fails to load with "The replay file is gzipped; decompress it before
  loading." Every launch needs an uncompressed file. The only exception is a replay the web host starts through the PlayPad
  handshake: in WebGL builds, the PlayPad package decompresses the file it fetches.
- **How a host controls a replay.** Play, stop, speed (0.25 to 8), moving to a tick and the playback state are internal to
  the package and reached by the PlayPad package, which reports them to its web host. They are not public API.

### Replay speed

- **`Time.timeScale` follows the speed.** A client-role replay stores the current `Time.timeScale` when it starts and sets it to the
  replay speed (1 at first), on every speed change, from any caller. Frame-driven visuals (Animator, DOTween, particles, `Update`) then keep pace
  with the simulation. The stored value comes back when the replay is torn down. Server-role replays never touch it.
- **Pause keeps the speed.** Pausing leaves `Time.timeScale` at the speed instead of setting it to 0, and a seek doesn't change it.
- **Opt out** with the `ELYMPICS_DISABLE_REPLAY_TIME_SCALE` scripting define (Project Settings > Elympics scripting defines). With it, client-role replays never
  write `Time.timeScale`, so frame-driven visuals no longer follow the replay speed.
- **Read the speed** with `IElympics.Replay` (null outside replays): `Replay.Speed`, and `Replay.SpeedChanged`, raised on the main thread after each
  actual change, with the new value. In a server-role replay the speed stays 1 and the event never fires. Both work whether or not the game defined
  `ELYMPICS_DISABLE_REPLAY_TIME_SCALE`. In C# 9, subscribe with `if (Elympics.Replay is { } replay) replay.SpeedChanged += ...;`.
- **React to a seek** with `Replay.Seeked`, raised on the main thread after a seek has installed the recorded state, with the tick now shown.
  Games whose client logic latches on match end (state machines, end flags) reset it there, since a seek back from the end leaves them in the
  ended state. It is client-role only, and a seek before the replay starts (which only picks the start tick) doesn't raise it.
- **A page-side clock warp is invisible to the SDK.** A web page that speeds up the player's clock (today's JoyFlick URL launches) makes
  `Replay.Speed` read 1, while Unity's frame time is warped too.
- **Game logic in `ElympicsUpdate` must not use `Time.deltaTime` anyway.** Use the tick duration; `Time.timeScale` only matters for
  presentation code.

## Server view: re-simulation and divergence report

A replay can also run in the **server role**. The Replay Controller's "Server view" toggle starts one in the Editor, and
a server build (`UNITY_SERVER`) always does. The game's server code runs for real (`OnServerInit`, `ElympicsUpdate`)
on the recorded inputs, the recorded RPCs that were invoked and the recorded `OnPlayerConnected` / `OnPlayerDisconnected`
callbacks, each at its tick. After every tick the result is compared with the recorded state of that tick, and the recorded
state is installed before the next tick, so one divergence does not cascade into the following ticks.
Bot callbacks (`OnBotsOnServerInit`, `OnInputForBot`) don't run: bots act through their recorded inputs. A tick where game code
throws is skipped: the first exception of each type is logged and reported as an `(exception)` entry, later ones are only counted (`gameExceptions` and the summary line). The rest of that tick is skipped, its state is not compared, and the replay carries on from the recorded state. A replay whose recorded state can't be installed (for example a game state deserialization handler that throws while the state is applied) stops at that tick with an `(install)` entry, writes the report and exits with 1. A re-simulated state that can't be serialized stops it the same way, with a `(snapshot)` entry. After such a stop, seeking does nothing.

Nothing leaves the process: no snapshots or RPCs are sent, no score is submitted, and `EndGame` called by game code is
only noted in the report. Seeking installs the recorded state of the target tick and continues from the next one. Callbacks
and RPCs of the skipped ticks do not run. In a batchmode server build the replay runs faster than real time and the process
exits when it ends: with code 0 when the report is written, also when the game diverged, and with code 1 when the report
could not be written, the replay could not start (load, validation, scene initialization), or it stopped on an `(install)` or
`(snapshot)` entry (the report is still written).

Run it headless on a server build:

```
MyGame.exe -batchmode -nographics --elympics-launch-mode snapshotReplay --elympics-replay-path C:\replays\match.replay --elympics-replay-report C:\replays\out\
```

(or with the `ELYMPICS_LAUNCH_MODE`, `ELYMPICS_REPLAY_PATH` and `ELYMPICS_REPLAY_REPORT` environment variables). The report is
a JSON file. `ELYMPICS_REPLAY_REPORT` is a file path, or a directory (ending in a separator) that gets
`replay-report-<match id>.json`. Without it the report goes next to a local replay file as `<replay file>.report.json`, and
otherwise under `Application.persistentDataPath`. The path is logged, with a one-line summary.

```json
{
    "reportVersion": "1.0.0",
    "replay": {
        "path": "C:\\replays\\match.replay",
        "format": "0.3.0",
        "game": "MyGame",
        "gameVersion": "1.2.0",
        "sdk": "0.32.0",
        "firstTick": 0,
        "lastTick": 1800,
        "hasRpcLogs": true,
        "complete": true
    },
    "ticksSimulated": 1801,
    "gameExceptions": 0,
    "firstDivergentTick": 412,
    "ignoredEndGame": { "tick": -1, "reason": "" },
    "divergences": [
        {
            "tick": 412,
            "networkId": 7,
            "behaviour": "Ball",
            "component": "Rigidbody",
            "componentIndex": 1,
            "field": "Velocity",
            "resimulated": "(1, 0)",
            "recorded": "(1, 0.2)"
        }
    ]
}
```

- `reportVersion` is the version of this format. An added field bumps the minor version; a removed, renamed or retyped field
  bumps the major version.
- `replay`: where the replay came from (`(in memory)` if it has no path), its format, game, game version and SDK, the first and
  last recorded tick, whether it has RPC and callback logs (`false` for format 0.2.0, where divergence is expected wherever
  the game uses RPCs or connection callbacks) and whether it ends with its end record (`complete`).
- `ticksSimulated` (every simulated tick, including ticks simulated again after an Editor seek), `gameExceptions` (every exception game code threw while simulating a tick, also those without an entry; an exception while comparing state is a `(layout)` divergence instead) and `firstDivergentTick` (`-1` if the game never diverged).
- `ignoredEndGame`: the tick (`-1` if none) and the match end reason of the first `EndGame` call by game code, which was ignored.
- `divergences`: the first divergence of each behaviour field. `component` and `componentIndex` (its position among the
  behaviour's observed components) tell fields with the same name apart. A divergence whose `field` is `factory`, `(layout)` or `(missing)` has no
  component: `component` is empty and `componentIndex` is `-1`. An entry whose `field` is `(exception)`, `(install)` or `(snapshot)` has `networkId` `-1`, `componentIndex` `-1`,
  an empty `behaviour`, the exception type name as `component` and its message as `resimulated`; only the first exception of each type
  gets an `(exception)` entry, and `gameExceptions` counts every such throw.

Each divergence is also logged as a warning. Replay with the scene that recorded the match, or the report
will name behaviours the scene lacks (a replay from another game version doesn't start, see [Match launcher](MatchLauncher.md#launch-data)).

## What game code must do

- **Persistent visuals read synced state.** Anything that stays on screen (positions, scores, health bars) must be derived
  from `ElympicsVar`s and snap to them when the state jumps. A seek installs the recorded state of the target tick (only
  the objects visible to the watched player), then continues from it; visuals built from earlier ticks do not carry over.
- **Renderers check `RenderData.Snap`.** It is true for exactly one `Render` call after the state jumped (first snapshot,
  reconcile that corrected a misprediction or re-anchored the client, reconnect, replay seek other than to the current tick or the next one). Draw the new state at once instead of interpolating from the old one.
- **One-shot effects come from tick events.** Sounds, particles and popups are triggered by events the simulation raises
  in a tick. A client replay re-runs those ticks, so it raises the same events again. Don't trigger them from state that
  is merely present after a seek.
- **Keep simulation state in synced variables.** A seek restores only synced state. A field outside it, such as a
  random generator seeded from the match seed in `OnMatchJoinedWithInitData`, keeps its value from before the seek.
- **Don't rely on live input.** Input is the recorded one. `OnInputForClient` is not called in a replay.
- **`OnMatchEnded` fires each time playback reaches the last tick,** once per pass. Seeking back and playing to the end
  again fires it again. A process started with `ELYMPICS_LAUNCH_MODE=snapshotReplay` quits at the end of the replay only
  in batchmode.
- **`OnGameStarted` fires again after a seek to before the game start.** Seeking back to a tick before the game start
  runs the start again on the next pass; a seek to a tick after it doesn't.
- **Server RPCs run in the tick after their snapshot.** An RPC the server sent on tick N is invoked on tick N+1, together
  with the state of tick N, as early as a live client could get it. This holds after a seek too.
- **Use `IElympics.IsReplay`** to hide controls that make no sense while watching, such as a ready button.
- **Replay in the scene that recorded the match.** A network id in a snapshot that the scene lacks is
  logged once, with the behaviour name, and skipped. A replay of another game version doesn't start (see above).
