# Contributing to Puck Academy

Start with the [Linux build](README.md#build-from-source). Use the same Puck build on the client and server. The code and saved files still use the original name, `PuckControl`.

## Where to make changes

| Area | Start here |
| --- | --- |
| Plugin lifecycle and controls | `src/Mod.cs`, `src/Menu.cs`, `src/Hud.cs` |
| Drills and shooting | `src/Drills.cs`, `src/Runner.cs`, `src/Shots.cs`, `src/Shooter.cs` |
| Editor and Workshop courses | `src/Builder.cs`, `src/Course.cs`, `src/Workshop.cs`, [format and design notes](docs/courses/PLAN.md) |
| Server state and messages | `src/Session.cs`, `src/Net.cs`, `src/View.cs`, [protocol and worked example](docs/server.md) |
| AI goalies and practice latency | `src/Goalie.cs`, `src/Ping.cs`, `src/Lag.cs` |

## Test a change

Run from the repo root. The scripts use the last Release build. They run Linux copies of Puck with their own home directories and block both audio backends. A direct launch with your usual home directory can overwrite your settings.

```sh
export ALSA_CONFIG_PATH=/dev/null PULSE_SERVER=unix:/nonexistent
./build.sh --build-only
tools/check-self.sh
```

The self-test prints its log directory, removes its game copy and exits with an error if the game fails or the PASS line is missing. Set `PORT` if 30777 is busy.

<details>
<summary>What the gameplay self-test covers</summary>

The script starts a dedicated server with `PUCKCONTROL_SELFTEST=1`. The self-test runs these checks.

- builds every drill toward both nets
- checks that every drill fits on the ice
- skates an ideal path through the same judging code a real rep uses
- checks every shooting spot toward both nets, on both sides and for both hands, including untouched passes and scoring examples
- checks that drills and shots wait on the spot (idle stick resting by the puck) and start when the skater moves, and that the example shows while waiting and H mid-shot redoes the shot
- plays a Mixed shooting round, requires all ten example shots to score and also checks a wide shot and both incoming passes
- runs successful and failed reps with a bot, checks six types of dribble motion and fires a puck into the bot’s stick to verify contact detection

It also checks ghost replay, free skating, course data, gear, defenders, drill stages and shot packs. See [SelfTest.cs](src/SelfTest.cs) for the individual cases.

</details>

For changes that affect other players, run `tools/check-server.sh` and check that both sides pass. Use `tools/check-goalie.sh` for goalie changes. `tools/check-all.sh` runs multiple games in parallel to measure drill pace and latency and repeat the gameplay checks. It prints a report, so inspect each verdict. These larger scripts can use substantial disk space. If overriding `WORK`, use a new, disposable absolute directory. Scripts can delete its contents.

## Pull requests and bug reports

- Include the Puck build, mod version, operating system and whether you used Practice, a hosted game or a dedicated server.
- Give steps to reproduce and what you expected. For a fix, include the checks you ran and any remaining gaps. A cropped screenshot helps with UI changes.
- Remove names, Steam IDs, addresses and local paths from logs or screenshots. Never upload a game copy, game assemblies, credentials or personal saves.
- Keep changes focused. Include source and credit for new assets. Contributions use the [project license](README.md#license), including the Puck linking exception for the mod and uploader.

## Optional assets

The mod builds from the checked-in assets. To regenerate the [drill diagram](docs/drills.png), install Matplotlib and run `python3 tools/render_layouts.py /path/to/layouts.json docs/drills.png` with the dump from the self-test. For menu thumbnails, run `tools/make-thumbs.sh` with a GPU and Python Pillow, then rebuild. See the [icon sources](assets/icons/README.md) for HUD artwork.

To regenerate the course pieces, run Blender in background mode from the repo root. Blender 5.3.1 produces the packed meshes and one GLB preview per piece. Review the results before replacing the checked-in file.

```sh
out=$(mktemp -d)
blender -b --factory-startup --python-exit-code 1 --python tools/models/build.py -- "$out"
cmp "$out/models.bin" assets/pieces/models.bin
```

## Workshop releases

Only maintainers need the uploader. It targets .NET 8 and uses the running Steam account. The checked-in [item](workshop/item.json) points to the live Puck Academy listing. Running `./publish.sh` without `--dry-run` submits an update.

1. Check the version, changelog, gallery and the `B<build>` tag in the item. Rebuild and test after each game update.
2. Make the matching source revision available to players and link it from the Workshop listing. Include the GPL, Puck exception and icon license with the DLL.
3. Run `./publish.sh --dry-run` to build and validate staging without uploading. Redact the account name and Steam ID before sharing its output.

The course editor cover and poster use Blender renders. The gallery shows scripted in-game captures. The current files are listed in `workshop/item.json`. The mod has a capture mode (`PUCKCONTROL_CAPTURE=<dir>`, game in `-batchmode` without `-nographics`): a bot plays each drill and its HUD is rendered on top. `tools/graphics/build.py` renders the earlier gallery and drill card with headless Chrome. The Ping tab uses simulated results during capture (`Ping.Mask`) to keep regional timings private.
