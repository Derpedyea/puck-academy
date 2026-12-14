<img src="assets/icon.svg" width="64" height="64" alt="">

# Puck Academy

A training mod for [Puck](https://store.steampowered.com/app/2994020/Puck/). Race your best ghost through nine stickhandling drills, practice shots from eight spots, or build a course and share it with friends.

[Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3835606855) · [Player guide](docs/playing.md) · [Server setup](docs/server.md) · [Changelog](CHANGELOG.md) · [Contributing](CONTRIBUTING.md)

![Nine drills from First Push through Control Circuit, showing the routes, gates and cones on the rink](docs/drills.png)

## Play

1. [Subscribe on Steam](https://steamcommunity.com/sharedfiles/filedetails/?id=3835606855), start Puck and enable Puck Academy under **Mods**.
2. Choose **Play → Practice**, pick a team and take a skater spot.
3. Press **F6** if the menu is closed. Pick **Drills → First Push** and start skating. **X** retries and **N** advances.

| To practice | Open with F6 |
| --- | --- |
| Stickhandling | [Drills](docs/playing.md#control-drills) tracks gates, cone hits, medals and splits against your ghost. |
| Finishing | [Shooting](docs/playing.md#shooting-mode) scores ten shots. Press **H** to watch the route and shot. |
| Playing against a goalie | **Free Skate → AI goalie** adds a goalie to each empty net. Press **G** for a puck. |
| Custom routines | [Courses → Mine](docs/playing.md#course-editor) builds routes, multi-stage drills and shot packs. |
| Online timing | [Ping](docs/playing.md#ping-practice) lets you rehearse with a chosen input delay. |

On a [server running the mod](docs/server.md), training is available during warmup. Records and ghosts stay on your PC.

## Build from source

The Linux scripts need Bash, GNU coreutils, GNU grep, a .NET SDK (8 or newer) and a local Steam installation of Puck. The mod targets .NET Standard 2.1 and references the game's own assemblies. The current Workshop target is **B1572**.

```sh
# For a non-default Steam library, uncomment and edit this line.
# export PUCK_DIR="/path/to/steamapps/common/Puck"

./build.sh --build-only
```

The default game directory is `~/.local/share/Steam/steamapps/common/Puck`. The output is `src/bin/Release/netstandard2.1/PuckControl.dll`. To install locally, run `./build.sh` without the flag. It copies the DLL to `Plugins/PuckControl/B<build>/` under Puck. Restart the game and enable the local mod. Use one copy at a time and rebuild after Puck updates.

The DLL and saves keep the name `PuckControl` from *Puck Control: Beginner Pack*.

## Test and contribute

```sh
ALSA_CONFIG_PATH=/dev/null PULSE_SERVER=unix:/nonexistent tools/check-self.sh
```

This runs the last Release build in a muted, temporary copy of the Linux game. See [Contributing](CONTRIBUTING.md) for multiplayer checks, the code layout and bug reports.

## License

Puck Academy is licensed under [GPL-3.0-only](LICENSE) with a [Puck linking exception](PUCK-EXCEPTION.txt) for the mod and Workshop uploader. See [third-party credits](THIRD_PARTY.md) for the icons, prototype dependencies and game imagery.

This is an unofficial mod. Puck and its libraries are distributed separately.
