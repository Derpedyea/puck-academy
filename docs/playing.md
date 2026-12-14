# Playing Puck Academy

## Control drills

![The 9 drills, drawn from the in-game geometry](drills.png)

| # | Drill | What it teaches |
|---|---|---|
| 1 | First Push | Pushing the puck into the net from centre ice: tap A/D, flat blade, Alt to let it slide back out |
| 2 | Straight Carry | Poke the puck ahead with an open blade and skate onto it, staying in a lane |
| 3 | Left Turns | Two laps around a cone, turning left (the easier side) |
| 4 | Right Turns | The same, turning right |
| 5 | Snake | Weaving through 5 cones |
| 6 | Figure 8 | A left loop, then a right loop |
| 7 | Stickhandle Lane | 8 forehand/backhand dribbles while gliding |
| 8 | Behind the Net | Around the net and tuck it in |
| 9 | Control Circuit | Everything at once, timed |

The order follows MiniMac's [Puck Training Camp: Beginner](https://www.youtube.com/watch?v=_DtUTfOF-Bw) (push, then open-blade push, then left and right turns, then snake, then stickhandling while moving). Better Hockey's [stickhandling progression](https://www.betterhockey.com/blogs/stickhandling/best-hockey-stickhandling-drills) adds figure-eights, obstacle weaves and a final timed circuit, and its advice to "log one number per session" is where the best times and medals come from.

## Controls

[Install Puck Academy](../README.md#play) and press **F6** in Practice or during warmup on a server running the mod.

| Key | Action |
|---|---|
| F6 | Open the menu: **Drills**, **Courses**, **Shooting**, **Free skate**, **Ping** and **Options** tabs. Hover a drill to preview it, click it (or press **1-9**) to start, **0** stops, **M** or the arrow keys switch tabs. **Esc** or F6 closes it |
| X | Restart the current rep (shooting: the round) |
| H | Shooting: show me how (a ghost player skates the route and takes the shot, 2 steps on screen) |
| N | Go to the next drill / spot |
| G | Free skate: a puck just ahead of your blade (your old free-skate puck goes) |
| X | Free skate: back to your spot, facing the way you saved it, with a fresh puck |
| B | Free skate: set your spot where you stand (starts at centre ice) |

In **Free Skate → AI goalie**, choose Easy, Normal or Hard to put a goalie in each empty net. This works in Practice and on servers you host. Starting a drill or shooting spot removes the goalies.

## Course editor

**F6 → Courses** opens the course editor beta. In Practice, choose **Mine** to find your drafts or create a new course, drill or shot pack. Choose **New course**, pick a piece from the shelf, click the ice to place it and press **Test**. Hover an icon for its action and shortcut. Find the shortcut list under **F6 → Options → Course Editor Controls**.

| Action | Controls |
|---|---|
| Place pieces | Click a thumbnail or press its number. Drag a wall, cone or tire for a row. Walls snap together. |
| Select and move | **V** switches to selection. Drag a box or **Shift+click** to select several, then drag them together. Right-click or **Esc** cancels. |
| Edit | **R** and **Shift+R** rotate in opposite directions. **Ctrl+D** duplicates, **Ctrl+C/V** copies and pastes, **Del** removes. **Ctrl+Z/Y** undoes and redoes. |
| Move the camera | Use the hand or orbit tool with left drag. Right-drag, **Space+drag** or **WASD** pans. Middle-drag or **Q/E** turns. Scroll to zoom. |
| Find a piece | **F** frames the selection. **Home** resets the view. |
| Edit parameters | Select a piece and press **P** or click the settings icon. Drag a slider or click its number to type an exact value. **Enter** applies the changes together. **Esc** cancels. **Ctrl+Z** undoes an applied edit. |
| Switch shots | Click a shot number or press **Page Up / Page Down**. |

You can also edit the timer and pass speed in the toolbar. Release the slider, press **Enter** or click away to save. **Esc** discards a typed value.

**New drill** builds a practice session of up to 12 stages. Start with **Stickhandling**, **Receive & shoot**, **Give & go** or **Back pressure**. **From mine** copies one saved course, shot or stage. To build from scratch, place a start, add any gates or loops in order, then choose **Route → Finish line** or **Shot → Goal**.

- **Shot** also holds the puck and passer. Leave them out to start with a puck in front of your skater. Touch the puck with your stick to start earning progress.
- **Give & go** adds a blue teammate to the route. Pass into their green circle from at least 2.5 m away, then touch the return before the next step. Select the teammate and press **P** to adjust return speed. Moving defenders can intercept passes.
- With nothing selected, press **P** to set a coaching cue, 1–4 repetitions, 2–60 seconds per rep, up to 20 dribbles and a cone-hit limit. Zero cone hits requires a clean run. Leave it at −1 for no limit.
- Press **+** to add a stage. Click empty ice to mirror, duplicate, reorder or remove a stage. **Page Up / Page Down** switches stages. **Test stage** practices the selected stage. **Test all** starts from the first and unlocks sharing after you clear every rep.
- A miss retries just that rep. The sum of successful rep times sets your result. Changing a rule or layout requires a new clear. Changing only the cue keeps it. Drills use one player at a time on a server, with the updated mod required at both ends.

**Gear** works in courses, drills and shot packs. Weave around tires, slide the puck under a deke bar or bank a pass off either yellow face of a rebounder. **Tire weave**, **Deke line** and **Triangle** place a complete pattern. Adjust each piece separately or undo the whole placement with **Ctrl+Z**.

Select a defender to choose whether it stands still, moves side to side, guards the net or chases the puck. Finish your own course once to publish it to Puck's Workshop or copy its code for a friend. **Popular** and **New** list shared courses. Finish one to like it. A server can run one course on the ice at a time and needs this version of the mod.

**Course settings.** Click the pencil beside the title to change the name, tip and timed course medal targets. Leave both times at zero for automatic targets on first completion. Gold must be faster than silver and cannot be faster than your finish. Shot packs award medals by score.

**Piece settings.** Select a piece for exact X and Z coordinates in metres from centre ice. Positive X points toward the shooting net. Positive Z goes to the right as you face it. Rotation uses whole degrees. Select several pieces to move them together. Goals stay fixed at a net.

| Select | Editable values |
|---|---|
| Puck in a shot pack | Pass speed from 0 to 144 km/h and direction. Zero starts with a stationary puck. |
| Any shot | Time limit from 2 to 20 seconds. |
| Moving defender | Choose patrol, guard or chase, then set speed from 0.5 to 10 m/s and range from 1 to 20 m. Patrol uses that distance on each side. Guards and chasers react to pucks inside that radius from their starting point. |
| Straight wall, hurdle or puck gap | Length from 1 to 9 m. Set it before dragging a row or resize an existing piece around its centre. Curves use a fixed radius. |
| Cone tool or a straight row of selected cones | Spacing from 1 to 12 m. Resizing a row anchors the end with the lowest X, then lowest Z. |

Settings on a placement tool affect the next pieces. Changing the layout of an existing course requires another finish before sharing. In a pack only the changed shot needs another goal. Names, tips and medal targets preserve the finish. Older courses still work. Custom wall lengths and defender settings require this update on both client and server.

**New shot pack** lets you build up to 20 shots. Place a start, then choose **Puck** for a stationary puck or **Passer** for a feed aimed just ahead of your skater. The first pass starts at 36 km/h. Select the machine and press **P** to change speed or direction. After moving the start, click **Pass to blade** to aim again.

You can also try this progression.

1. Pick **Slot shot** to start with a stationary puck. Use **+** and choose **Cross-slot pass** to receive a moving puck in the same lane.
2. Select the puck and use **Pass to blade** to aim just ahead of the skater. Adjust the speed or turn the pass with **R**. The dashed line shows direction. Walls and defenders can still cut it off.
3. Click empty ice for **Mirror copy** to work the other side. Add **Back pressure** for a chasing defender and a shorter clock. Use the left and right arrows next to the timer to reorder shots.
4. **Test shot** skips unfinished setups. Score with your own stick on each shot to unlock publishing. **F6** returns to the editor.

During a scored pack you get one try per shot. Press **H** to leave the round and repeat the current shot for practice. **X** retries it and **N** moves on. Press **H** again to start a fresh scored round from shot one.

## Practice settings and scoring

**Options tab:** change any of these keys (click it, press the new key; Esc cancels). It won't take number keys or keys Puck uses, and picking one of the mod's other keys swaps them. Toggles: open the menu when you join Practice, the join hint, the drill panel, the ghost, the shooting example being on from the start, and results in chat. Buttons: use the other net, reset keys, reset medals (asks twice). Saved to `Puck/PuckControl_config.json`.

The preview images are real renders of each drill and shot from the game, made headless by `tools/make-thumbs.sh` and embedded in the DLL.

You can also use chat commands: `/pc 3`, `/pc snake`, `/pc shoot 5`, `/pc shoot wrap`, `/pc free` (free skate), `/pc next`, `/pc retry`, `/pc stop`, `/pc list`, `/pc flip` (use the other net) and `/pc reset` (wipe your records).

**No countdown:** you're placed on the spot and the clock starts when you skate (W/S/sprint) or move the puck. Turning (A/D) and free look don't start it, so look around first.
**Rules for a rep:** The puck goes through the green gates in order. Only the next gate is bright green, and the 2 after it are faint. A loose puck costs nothing. Only leaving it behind (6 m away for 3 s, or 15 m away) restarts the rep. Leaving a lane fails it too. Cones have no physics. If the puck touches one, the cone falls over and you can't get gold on that rep.
**Dribbles** (Stickhandle Lane): one dribble each time your stick sends the puck the other way across your body, forehand to backhand or back. Narrow dribbles out on the forehand side count. Puck wobble under 25 cm doesn't count, and neither does turning while the puck slides free with no stick on it. The counter flashes green on each one.
**Medals:** Finishing the drill earns bronze. Beating the silver time earns silver. Beating the gold time with no cones hit earns gold.
**Ghost:** after your first clear of a drill, a see-through copy of your fastest run (skater, stick and puck) skates it with you on every rep. Its puck is cyan, so you can tell it from yours, and it fades out when it's right on top of you so it never hides your puck. Each gate shows your split next to the clock: green `-0.4` = ahead of the ghost, red `+0.3` = behind. Beat its time and you race the new one. It replays toward either net. Turn it off in Options. Shooting has no ghost (it's scored by goals, not time). Ghosts are saved to `Puck/PuckControl_ghosts.json` and wiped with "reset medals".

## Shooting mode

You start in an awkward spot. The clock (3.5-5.5 s) starts when you skate or move the puck, then score before it runs out. A round is 10 shots, alternating sides of the net. Gold is 8/10, silver 5/10, bronze 3/10.

Press **H** for a worked example: a blue ghost player carries the puck along the green route, winds up and shoots, on a loop; the part of the net to aim at glows green, with 2 steps on the HUD. It stays on for every shot until you press H again. Pressing H mid-shot puts you back on the spot, and that shot doesn't count.

| # | Spot | The problem |
|---|---|---|
| 1 | Sharp Angle | By the goal line, facing the boards |
| 2 | Backhand Side | Puck on your backhand in the slot (3.5 s) |
| 3 | Back to the Net | Facing away from the net: turn and shoot |
| 4 | In Your Skates | Puck behind you |
| 5 | Wraparound | Start behind the goal line |
| 6 | Pass From Behind | A pass slides in past you |
| 7 | Cross-Ice Pass | A pass across the slot |
| 8 | Off the Boards | Puck on the side boards, long shot |
| 9 | Mixed | Every spot once in a shuffled order, then repeat |

The backhand and pass spots follow your handedness setting. A shot that goes wide of the net ends right away.

Your bests are saved to `Puck/PuckControl_records.json`. Keys can be changed in `Puck/PuckControl_config.json`.

## Ping practice

Practice runs on your own PC, so your skater reacts the instant you press a key. Online it doesn't. Puck's server runs the physics and the game has no client-side prediction, so your skater, stick and puck all move one round trip after your input. Only the camera turns at once.

The **Ping** tab tests your ping to every region Puck hosts matches in and lists them, fastest first. These are the data centres the matchmaker pings, which the New Server window lists by city. Click a region and Practice plays with that ping. The slider sets any ping from 0 to 300 ms. A "39 MS SIMULATED" chip sits top left while it's on, so you don't forget it.

- How it's measured: the same way Puck measures it. The mod opens a TCP connection to the region's probe, sends "ping" and times the echo. It does this 3 times and keeps the middle one. The region list comes from Puck's backend and is cached in the config, so the tab also works offline.
- How it's simulated: with Puck's own practice latency (Settings, new in B1572), which holds your inputs back before they reach the server. The tab just sets that number to your real ping, so changing it in Settings changes it here too. It only applies in Practice. On someone else's server, your ping is already real, and the tab shows it.
- Colours: green under 60 ms, yellow under 120, red above. Puck's matchmaking ping limit defaults to 50 ms.

## Limits and timing

- On a server, training is open during warmup only, and you need the mod yourself to see the markers and HUD. Your markers are drawn on your screen only.
- Shooting medal thresholds (8/5/3 of 10) are a first guess. No bot can shoot like a player, so they aren't measured. The self-test proves that every worked example scores: a firm shot from its shooting spot at its aim point.
- The medal times are measured, not guessed. `PUCKCONTROL_PACE=1` has a bot skate each drill on real inputs: the game's own skating physics and sprint stamina, with the puck carried for it. Gold sits about 10-20% above the bot's best clean run, and every gold is reachable that way. For Snake, the bot gets there by skating straight and pulling the puck around the cones. Run everything in parallel with `tools/check-all.sh` (pace check, self-tests and the ping-simulation test, about 3 minutes).
- Puck's practice latency is a fixed delay: it doesn't add jitter or packet loss. `PUCKCONTROL_LAGTEST=1` restarts a headless copy as a host, drives the host's own skater and times each key press to the server: 150 ms set means about 150 ms more than with it off, give or take one 5 ms input tick. `tools/check-lag-real.sh` checks the sim against a real connection: a headless server and client with a UDP relay between them adding lag (`tools/udp-delay.py`), timed from key press to your own skater visibly moving, next to a host with the sim at the same ping. The timings are CPU-sensitive, so close Puck before running it.
