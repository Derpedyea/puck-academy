# Changelog

Puck Academy on the Steam Workshop (item 3835606855).

## Unreleased

- Pressing R during training no longer spawns an extra puck.
- The editor now puts category tabs above equal-width piece buttons. Drag sliders or type exact values. Find the controls guide under Options.

## v1.7.0 (2026-12-11) — Course editor beta
- **New drill** combines routes, passes, give-and-go teammates, defenders and shooting in up to 12 stages. Copy a saved layout or start from four templates. Set reps, time, cone and dribble targets and a cue for each stage.
- Retry just the missed rep. Test one stage while editing, then clear the full drill to share it.
- New **Courses** tab. Build your own course in 3D on the rink: gates, loops, cones, defenders, walls and puck gaps. Press **Test** to skate it right away.
- The builder shows Puck’s own puck and goals. Low gate markers keep defenders in view, and the dividers match the rink boards.
- **Gear** adds tires, raised deke bars and two-sided rebounders to courses and shot packs. Drag a row of tires or place a tire weave, deke line or triangle in one click.
- In a shot pack, **Passer** places Puck’s own puck shooter and aims the pass toward your stick. **Puck** starts the shot with a stationary puck.
- Walls snap to each other, and you can drag to lay a whole row. Cones lay in rows too.
- Pick several pieces at once: drag a box or Shift+click. Then move, turn, copy or delete them together.
- Defenders can move. Pick one and choose: stands still, side to side, guards the net, or chases the puck.
- Build a **shot pack** too: up to 20 shots in a row. Set where you start, where the puck comes from, how fast and how long you get. One try per shot, medals for how many you score.
- Share it: finish your own course (or score every shot of your pack) once, then publish it to Puck's Workshop, or copy its code and send it to a friend.
- Play what other people made from Popular and New, with medals, and your own ghost on courses.
- The "Control Drills" tab is now called "Drills".

## v1.6.0 (2026-12-10): Works on Puck B1572
- Runs on Puck B1572 again. Older versions of Puck aren't supported any more.
- Drills and shooting spots now use Puck's own cones, gates, markers, puck shooter and key icons instead of ours.
- Hit a cone and it falls over, so you can see which one cost you gold.
- Shooting: the worked example (H) is now a blue ghost player that skates the route, winds up and shoots. Aim for the green part of the net.
- Behind the Net: the gates no longer stick into the net.
- The ghost's whole stick shows, not just the tape.
- The Ping tab now sets Puck's own practice latency. It works in Practice only, no longer on servers you host.

## v1.5.3 (2026-11-18): Easier to tell your puck from the ghost
- The ghost's puck is now cyan instead of a faded copy of yours, so you can tell which puck is yours.
- The ghost fades out as it gets close to you (gone inside 1.5 m), so you never look at your puck through it.

## v1.5.2 (2026-11-15): Smarter AI goalies
- Normal and Hard goalies move on the pass: they read who it's going to and push across before the shot, so one-timers to the near post get stopped more often.
- Goalies turn to face the puck without spinning past it, and play a little deeper when someone is open in the slot.
- Fixes: a goalie that pushed across for a pass can still make the save, deflections get re-read, and Easy no longer reacts faster than it should on servers with a higher tick rate.

## v1.5.1 (2026-11-13): Fixes
- Free Skate with AI goalies on now clears the warmup pucks, so it's just your puck. The goalies made the mod think you weren't alone, so the warmup pucks stayed.
- Stamina refills to full every time a drill rep, a shot or a Free Skate reset (X) starts.
- AI goalies skate around the net instead of getting stuck behind it.

## v1.5.0 (2026-11-12): AI goalies (beta)
- New **AI GOALIE** row in the F6 menu's Free Skate tab: **OFF / EASY / NORMAL / HARD** puts a bot goalie in each empty net. Also `/pc goalie [easy|normal|hard|off]`. Host only.
- It plays like a human Puck goalie: square at the top of the crease, skates with the same inputs a player has, drops into the butterfly for the shot and swipes with its stick. It reads passes and back-door options, and clears loose pucks up the ice.
- Levels differ in reaction time (0.30 / 0.20 / 0.13 s), how often it misreads a shot, and how far out it plays. In a 60-shot test it stopped ~70% / 78% / 87%.
- Marked **BETA** in the menu: it's still being tuned.
- Free Skate clears the 8 warmup pucks when you're alone on the server.

## v1.4.0 (2026-11-11): Ping practice
- New **PING** tab in the F6 menu. It tests your ping to all 19 regions Puck hosts matches in (the servers its matchmaker uses) and lists them fastest first, with signal bars.
- Click a region and Practice plays at that ping, or set any ping from 0 to 300 ms yourself. **NO LAG** turns it off.
- Your skater, stick and puck react one round trip late, like online, and the camera still turns at once. Checked against a real server and client with 100 ms of network lag: the real connection added 105 ms from key press to your skater moving, and the sim added 103 ms.
- Works in Practice and on servers you host. On someone else's server, the tab shows your real ping there.
- A small "NN MS SIMULATED" tag shows in the corner while the lag is on.
- The ping test only talks to Puck's own region servers, and the results stay on your PC.

## v1.3.0 (2026-11-08): Ghosts, server support, Free Skate
- Ghosts: after your first clear, a see-through replay of your best run skates each drill with you, with green/red splits at every gate. You can turn it off in Options.
- Server support: on any server running the mod, everyone with it can train during warmup, each on their own puck. Medals stay on your PC.
- Free Skate tab: **G** puts a puck on your stick, **X** takes you back to your spot, **B** sets the spot.
- The menu opens by itself when you join Practice. You can turn this off in Options.
- Fixed Off the Boards: the puck sat too close to the wall and pushed you away.

## v1.2.0 (2026-11-07): Puck Academy
- Renamed from *Puck Control: Beginner Training Pack*. Medals and settings carry over.
- New F6 menu in Puck's own style, with a preview of every drill and shot. Click one to start.
- Options tab: rebind every key, and turn the join hint, HUD, shooting example and chat results on or off.
- Training HUD redone: big clock, medal pace and icon counters up top. Tips and key prompts only show while you wait.
- A "Press F6" hint when you join Practice.

## v1.1.0 (2026-11-07): Shooting
- Shooting mode: 8 awkward spots plus Mixed, in 10-shot rounds. **M** switches mode.
- **H** shows a worked example of each shot.
- Reps start when you move, so you can look around first.
- Removed loose-puck scoring.

## v1.0.0 (2026-11-07)
- First release as *Puck Control: Beginner Training Pack*: 9 timed control drills with medals and saved bests.
