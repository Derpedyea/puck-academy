# Server support

Puck Academy runs on any server that has it enabled: Practice, a server you host from the menu, or a dedicated server. Everyone on it can train during **warmup**, each with their own puck, markers and medals.

## For server owners

Add the mod to the server's `server_config.json` (or `PUCK_SERVER_CONFIG`). Dedicated servers download enabled Workshop mods by themselves (`SteamWorkshopManagerController`, game code):

```json
"mods": [ { "id": "3835606855", "isEnabled": true, "isClientRequired": false } ]
```

- `isClientRequired: false`: anyone can join. Players with the mod get the F6 menu, markers and HUD. Players without it play normally. If they type `/pc`, they get a chat line telling them where to get it.
- `isClientRequired: true`: the game asks players without it to subscribe before joining. The server browser marks the server as modded.
- Training is open in `GamePhase.Warmup` only. When a game starts, every session stops, its pucks go, and players get the line "Training stopped: the game is starting." Practice always stays in warmup.
- Each player trains on their own puck. The mod never touches other pucks on a server; Practice still clears the ice each rep, as before. The mod puts a new session on the net fewer other players are training on.
- The server keeps no records. Medals and best times stay on each player's PC (`PuckControl_records.json`), so they carry across Practice and every server.

## Architecture

```
 player's PC (client)                          server (or the same process in Practice)
 ─────────────────────                          ─────────────────────────────────────────
 Controls / Menu  ── Modes.* ── View.Request ─► Sessions.OnMessage ─► Session (one per Player)
                                                                        ├─ Runner  (drills)
 View  ◄── state / events ───────────────────── Session.Emit / Publish  └─ Shooter (shooting)
  ├─ DrillView / ShotView (HUD reads these)
  ├─ Markers (gates, cones, example, built locally)
  └─ Store  (records, config, rating prompt)
```

- **Transport** (`src/Net.cs`): NGO named messages `PuckControl.c2s` and `PuckControl.s2c`, one JSON `Msg` each. When the target is this same process, they skip the network but still go through JSON. That covers the host in Practice, and the headless tests where the dedicated server watches its own bot. Practice and servers run the same code.
- **Server** (`src/Session.cs`, `Runner.cs`, `Shooter.cs`): it is the authority. It spawns pucks, teleports players, and judges gates, cones, lane, dribbles and goals. It never calls `Hud`, `Menu` or `Store`.
- **Client** (`src/View.cs`): mirrors the state, rebuilds the layout and markers locally (same drill + same net = same geometry), keeps the clock running between messages, and awards medals into the local records.

## Protocol (v1)

Every message is `{"t": "<type>", ...}`. Absent fields mean "not set". Each side ignores fields and types it doesn't know, so new fields don't break older peers. Bump `Net.Protocol` only for changes that break.

### Client → server

| t | fields | does |
|---|---|---|
| `hello` | `v`, `ver` | "I have the mod". The client sends it on joining (up to 6 tries, 2 s apart) and the server answers `welcome`. Only clients that said hello get messages. |
| `start` | `mode` (`drills`/`shooting`/`free`), `index`, `example` | start a drill, a shot (index into `Pack.Drills` / `Shots.All`) or free skate. `example` = Options' "example by default". |
| `course` | `course`, `index` | start this course, custom drill or shot pack (its code, see `src/Course.cs`). `index` = its maker trying a pack out from that shot on. Refused while somebody else is on a different one |
| `stop` / `retry` / `next` / `flip` | | as the keys |
| `example` | | H toggles the worked example for built-in spots. In scored packs it enters unscored repeat mode. Press again for a fresh round. Ignored in the builder test. |
| `act` | `action`: `puck` / `spot` | free skate: G (puck to your stick), B (set the reset spot). `retry` = X, back to the spot |

Every request may carry `example`, which the server remembers for later starts.

### Server → client

| t | fields | client does |
|---|---|---|
| `welcome` | `v`, `ver`, `allowed`, `why`, `courses` (this server can do courses) | marks the mod available; warns once if the protocol differs |
| `allowed` | `allowed`, `why` | warmup opened or closed; closes the menu if closed |
| `state` | see below | updates the mirror + markers |
| `course` | `course`, `index` | the course standing on the ice, empty = none. `index` = which shot of a pack or stage of a drill. Sent to everyone with the mod. A big one can arrive after the `state` that refers to it |
| `defenders` | `at` (x, z, turn for each defender that moves, in the course's own order) | moves them on the ice. Up to 30 times a second, only while they move |
| `attempt` | `id` | `Store.Get(id).Attempts++` |
| `drill` | `id`, `ok`, `time`, `cones`, `gates`, `why` | clear: medal + record + banner + chat line. Fail: the "Again" banner |
| `shot` | `id`, `ok`, `why`, `goals`, `shotNo` | GOAL/Miss banner; on shot 10 the medal + record (+ the rating prompt on a gold) |
| `pulse` | | the dribble counter flash |
| `spot` | | free skate: the "Spot saved" banner, naming your own retry key |
| `banner` | `title`, `sub`, `secs`, `color` (`#rrggbb`) | a banner, for modes that need a custom one |
| `cmd` | `action` | `/pc help`, `list`, `menu`, `reset`. They're about your own records, so the server passes them back |

`state` is sent when something you can see changes, and once on `welcome`:

- always `mode` (`drills` / `shooting` / `free` / absent = idle), `index`, `state` (`Ready` / `Running` / `Result` / `Idle`), `net` (net mouth `[x,y,z]`; the client picks its nearest net)
- Custom drills use `spot` and `shotNo` for the zero-based stage and rep. `receiving` means the next touch must collect a give-and-go return. Only the final rep awards a clear. One player owns the changing layout until they stop.
- drills: `cid` (a course's key, sent instead of `index`), `gold` and `silver` (this player's course times), `gates`, `dribbles`, `cones`, `hit` (cone indices), `pid` (your puck's NetworkObjectId), `elapsed` (seconds at send; the client counts on while `Running`)
- free: `at` (the reset spot `[x,y,z]`), `facing`
- shooting: `spot` (index into `Shots.All`, differs from `index` in Mixed), `side`, `hand`, `shotNo`, `goals`, `results` (bool per shot), `example`, `limit`, `left` (seconds at send). A shot pack sends `cid` instead of `index`, and `spot` is the shot in it. When `repeat` is true the server loops that shot and sends result banners without record events.

## Adding a mode (Free Skate is the worked example: `src/FreeSkate.cs`)

1. **Server logic** is a plain class owned by `Session` (like `Runner`). It reads `session.Player`, spawns with `Session.SpawnPuck` and clears with `Session.ClearIce(ownPuck)`. Never use `Server_DespawnPucks`: on a server that removes everyone's pucks. Gate starts with `Sessions.Allowed(out why)`.
2. **Requests** get a new `t` (or `t: "act"`, `mode`, `action`). Handle them in `Sessions.OnMessage`.
3. **State**: add fields to `Msg` and fill them in `Session.Publish`. Mirror them in `View.OnState` and draw markers in `Markers`.
4. **Feedback** goes through `session.Emit(new Msg { t = "banner", ... })` or a new event type, never through `Hud` directly.
5. **Client-only features** hang off `View`, like ghosts (`src/Ghost.cs`): `View.OnState` calls `GhostDriver.OnRepStart` on Ready → Running (finding your puck by the state's `pid`), `OnGate` when `gates` goes up (that message's `elapsed` is the split), `OnResult` on the `drill` event (which carries `gates` too, for a last gate crossed on the finishing frame) and `OnStop` when the drill ends. `View.Tick` calls `OnTick`. The server knows nothing about ghosts.

## Tests

- `tools/check-all.sh`: self-tests and pace, now through the loopback path. The bot's session gets its view in this process.
- `tools/check-server.sh`: two headless games. One is a dedicated server; the other joins it as a client over localhost, both running the mod. The test server approves the made-up Steam id without the backend (`NetTest`, test-only Harmony patch). The client process loads plugins by starting a server, shuts it down, then joins.
  - Covered: hello/welcome, a menu start, the client's markers, the server judging the rep, the client writing its records, the server writing none, and `/pc` from a player without the mod.
  - Also covered: leaving warmup stops training and refuses starts, coming back reopens it, shooting + H, stop, and the session cleaned up when the client leaves.
