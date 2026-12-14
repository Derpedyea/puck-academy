# Agent notes

## Headless tests must be muted

Headless Puck still plays sound. Even `-batchmode -nographics` opens a 100% volume audio stream (FMOD) on the user's speakers. Mute every game you launch:

```sh
ALSA_CONFIG_PATH=/dev/null PULSE_SERVER=unix:/nonexistent ./Puck -batchmode ...
```

Tools using `run_game` set both values as a safeguard. You need both. Block only PulseAudio and FMOD falls back to ALSA, which PipeWire still plays. With both blocked, FMOD finds no device and the game runs silent. Self-test still PASSes (`-nographics`), and GPU batchmode runs too.

This applies to `tools/check-self.sh`, `tools/check-all.sh`, `tools/check-server.sh`, `tools/check-goalie.sh`, `tools/film-goalie.sh` and `tools/make-thumbs.sh`. Run them with the two variables exported, since the game inherits them:

```sh
ALSA_CONFIG_PATH=/dev/null PULSE_SERVER=unix:/nonexistent tools/check-all.sh
```

To check a run is silent, the game's PID should own no PipeWire objects while it runs:

```sh
pw-dump | grep -c "\"application.process.id\": $PID,"   # want 0
```

## Puck build folders

From B1572 on, Puck blocks a mod that has no folder for the current build (`Plugins/PuckControl/B1572/PuckControl.dll`, same layout in the Workshop item), unless the player force-enables it. `build.sh`, `publish.sh` and `tools/game-copy.sh` read the build number from the installed game, so after every Puck update: rebuild, rerun the checks, update the `B<build>` tag in `workshop/item.json` and publish again.

`tools/game-copy.sh` gives each headless run its own copy of the game and its own `HOME`. Never run a test game with your real `HOME`: it rewrites your Puck settings when it quits.
