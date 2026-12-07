# Endpoints

The SDK talks to four Elympics services: the API, the lobby, the game servers and the platform (the PlayPad guest login).
`ElympicsConfig` holds none of them. Each address is resolved in this order, and the first match wins:

1. A test override (tests only).
2. An `ELYMPICS_*` launch parameter (below). The Editor reads them when Play Mode starts.
3. The Editor preference (Preferences > Elympics; Editor only).
4. Production.

A build never reads the Editor preference, so it uses Production unless it is launched with parameters.

- If the Editor preference is not Production when you build a player (not a dedicated server), the build logs a warning:
  "This build connects to Production; your Editor uses Staging." It prints the launch parameters that point the build at the
  same cluster.
- A player (not the Editor or a dedicated server) logs the addresses it resolved at startup, for example
  `Elympics endpoints: api https://api.elympics.ai, lobby https://lobby.elympics.ai, game servers https://gs.elympics.ai/, platform https://api-us.joyflick.com/v2/platform.`
  Check this line first when a build talks to the wrong cluster.

## Presets

| Environment | API | Lobby | Game servers | Platform |
| --- | --- | --- | --- | --- |
| Production (default) | `https://api.elympics.ai` | `https://lobby.elympics.ai` | `https://gs.elympics.ai` | `https://api-us.joyflick.com/v2/platform` |
| Staging (company VPN only) | `https://api-server.stg.elympics.ai` | `https://lobby.stg.elympics.ai` | `https://gs.stg.elympics.ai` | `https://api-eu-stg.joyflick.com/v2/platform` |
| Custom | your own URLs | | | |

Staging works only on the company VPN. Without it, requests to Staging fail.

## Preferences > Elympics

The Editor preference (Preferences > Elympics) selects Production, Staging or Custom, and with Custom lets you type the four
URLs. It is stored in EditorPrefs, so it belongs to the user and the machine, never to the project or version control, and
every Editor on the machine shares it. Multiplayer Play Mode virtual players that are already open pick up a change after a
restart.

The page checks that the chosen endpoints answer, with a 5 s timeout:
- Production and Staging: one check, of the platform's `/health`.
- Custom: each URL on its own. The API must list its regions (`Regions/unity-format`). The lobby counts as up for any HTTP
  answer below 500. Game servers are checked at `<region>-<host>/health` for every region the API lists. The platform must
  answer on `/health`.

The game list and game configs are edited in Project Settings > Elympics (Tools > Elympics > Elympics Settings opens it).

## Launch parameters

Every parameter can be given as an environment variable, a command-line argument or a URL query key (WebGL).
Endpoint values from a URL query must be https Elympics hosts (`*.elympics.ai`; the platform endpoint also accepts `*.joyflick.com`), while environment variables and command-line arguments may point anywhere.

| Parameter | Command line | URL query | Sets |
| --- | --- | --- | --- |
| `ELYMPICS_API` | `--elympics-api=<url>` | `elympicsApi` | API |
| `ELYMPICS_LOBBY` | `--elympics-lobby=<url>` | `elympicsLobby` | Lobby |
| `ELYMPICS_GS` | `--elympics-gs=<url>` | `elympicsGs` | Game servers |
| `ELYMPICS_PLATFORM` | `--elympics-platform=<url>` | `elympicsPlatform` | Platform (guest login) |
| `ELYMPICS_GUEST_SLOT` | `--elympics-guest-slot=<name>` | `elympicsGuestSlot` | Which saved guest account the standalone PlayPad login uses |

`ELYMPICS_GUEST_SLOT` is read by the PlayPad package. Its default is the Multiplayer Play Mode player name, else `default`,
so every virtual player gets its own guest account. The value `new` logs in as a fresh guest on every start and saves nothing.
