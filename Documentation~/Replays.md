# Replays

A recorded match plays back in the **client role**: the game runs its own client code, with the recorded inputs of the
chosen player in place of live input. The recorded server snapshots correct the simulation as they would in a real match,
so a deterministic game replays with no corrections. Nothing is sent anywhere, `IElympics.IsReplay` is `true`, and
`MatchInitialData.IsReplay` is `true` in `OnMatchJoined`.

The player to watch is picked by user ID, then by player index, then it is the lowest-numbered human player
(`SnapshotReplayLaunchData.UserId` and `.Player`). Playback starts, and seeks go no earlier than, the first snapshot
the server sent to that player, so the game never predicts from state its live client didn't have. Files in format
0.2.0 don't record that, so they start from the first recorded snapshot.

In the Editor, the Replay Controller drives play, pause and seeking. Its "Server view" toggle plays the recorded
server state only, without running game code.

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
- **Replay in the scene and game version that recorded the match.** A network id in a snapshot that the scene lacks is
  logged once, with the behaviour name, and skipped.
