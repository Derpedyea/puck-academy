# Course editor + sharing: design plan

The course editor shipped in the [v1.7.0 beta](../../CHANGELOG.md). See the [player guide](../playing.md#course-editor) for current controls. The design notes below include earlier proposals.

Open [the standalone prototype](prototype.html) locally. To rebuild it, run `npm ci && npm run build` in [proto](proto/) with Node.js and npm.

## Custom drills

[Ice Hockey Systems’ figure-eight station](https://www.icehockeysystems.com/hockey-drills/figure-eight-passing-and-shooting-station-1) links turns, passes, receptions and a release. The editor supports that sequence with loops, give-and-go targets and a goal. A blue skater returns the puck toward the current blade position. It stays at the spot chosen by the creator. Existing red defenders can patrol, guard or chase.

Drills share the layout editor with shot packs. Each stage starts with an `@ seconds reps dribbles maxConeHits cue` line. The cue is optional and does not affect records. Players must touch the puck before progressing, including after a teammate returns it. One clear sums all successful rep times, excluding retries and time spent waiting. The server resets the current rep on a miss. Switching stages replaces the physical layout, so each drill has one active skater. Multi-stage runs have no ghost.

The limits of 12 stages, four reps per stage and 60 seconds per rep keep the maximum scored time within the existing medal range. The combined layout still has the 250-piece limit and Workshop size check. Earlier clients cannot parse stage headers.

## Training gear

- [Tire Stickhandling Shot](https://icehockeysystems.com/hockey-drills/tire-stickhandling-shot) combines a weave and a finish on net. Drag a line of tires for a straight run or use the staggered four-tire pattern.
- The [HockeyShot Dangler](https://www.justhockeytoronto.com/en-us/products/20214507) has weighted feet under a raised shaft. Thread the puck through the middle and skate around the ends. The triangle of three independent bars gives you a corner for [HockeyShot’s toe-drag drill](https://hockeyshot.com/blogs/training-academy/drill-13-toe-drag-with-attack-triangle).
- The [Give-N-Go passing aid](https://givengohockey.com/pages/passing-aid) inspired the return faces and carrying handle. Aim at the yellow band from either side. The rebound uses the server’s puck physics.
- The models are sized for Puck’s 30 cm puck. Spacing, speeds and bounce are game tuning choices. The three patterns expand to ordinary pieces. Passer sets the existing shot puck’s velocity and displays the local game's PuckShooter at its outlet. Clients and servers need a build that recognizes the new gear IDs.

## Proposed
- **Hosting:** Puck's Steam Workshop. A course is a data-only item; its layout goes in the item's metadata (5000 byte limit, a 40-gate course is about 1.6 KB), so playing one needs no subscribe or download.
- **Courses tab** in the F6 window: Popular / New / Mine. The preview is drawn from the layout. "Control Drills" becomes "Drills" so six tabs fit.
- **Editor:** a full-screen 3D builder over the rink, orbit camera. Shelf of ready-made pieces at the bottom in five tabs (Route, Cones, Walls, Gear, Ready-made). Pieces snap to a grid, walls to each other's ends. Dragging with a wall, cone or tire in hand lays a row. Without a piece in hand: drag a box or Shift+click to pick several, then move, turn, copy or delete them as one (one undo step). Test skates the course with the puck. (The first version, a flat top-down board, was rejected 2026-12-10.)
- **Defenders:** the maker picks what each one does: stands still, side to side (3 m each way), guards the net (stays between it and the puck), or chases the puck (goes round walls, pokes it away after 0.3 s in reach). They only move while somebody is playing and start every attempt on their spots. The server moves them.
- **Shot packs:** Rocket League's training packs for Puck. Same files, codes, tab and publishing as a course, but a list of up to 20 shots. Each shot: where you start, the puck (place, direction, speed; 0 = lying still, else it's passed when you move), a time limit, and cones, defenders or walls. One try per shot, medals at 80 / 50 / 30 % scored. You must score every shot once before you publish.
- **Publish:** you must finish your own course first. Medal times start at your time x1.15 (gold) and x1.6 (silver), adjustable, never under your own time.
- **Like:** only after you finish the course.
- **Share code:** Workshop number if published, the layout as text if it's a draft.

## Not in v1
Leaderboards, our own server, tags and search.

## Borrowed
- The toy builder in the user's screenshot (2026-12-10): tabs on a bottom shelf of 3D thumbnails, small toolbar on top, outline on the ground under the picked piece, the level as a floating model.
- Trackmania: finish your own track before you can publish it; medal times come from that run. https://www.trackmania.wiki/wiki/Medals
- Super Mario Maker 2: popular/new lists, own courses kept apart, cleared flag and likes on each row. https://supermariomaker.nintendo.com/news/course-world-tips
- Rocket League custom training: share codes, test while editing. https://www.rocketleague.com/news/customize-your-training-soon
  - How a pack is made: add shots, place the ball and car, set the ball's speed and path, test inside the editor. https://dignitas.gg/articles/how-to-create-custom-training-packs-in-season-7
  - What's in one: code, name, difficulty, tags, then a list of rounds, each a time limit + ball (place, direction, speed) + car. https://github.com/Antigravi-ty/RLDump
  - [Shot navigation and mirroring](https://www.rocketleague.com/news/season-7-changes-coming-to-custom-training) inspired selectable shots and mirror copies. The author chooses the sides. Everyone gets the same sequence for a scored run.
  - Left out for now: shuffle, goalie packs, a puck in the air.
- The [Puck](https://store.steampowered.com/app/2994020/Puck/) B1572.5 practice rink is the visual reference. The builder uses the installed game’s skaters, sticks, cones, puck and goals. The mod ships its own divider and marker meshes, plus shelf pictures taken in the game. The boards follow the rink’s smooth white faces, thin blue rail and yellow base. Low striped markers leave the play visible above the gates.

## Building a shooting progression

- [Hockey Canada practice plan](https://cdn.hockeycanada.ca/hockey-canada/Hockey-Programs/Drill-Hub/Downloads/Practice-Plans/practice_plan_01_e.pdf) uses repetition and changes sides. Practise a single shot as many times as needed. Restart the scored run from the beginning so repeated attempts never earn a medal.
- [Hockey Canada, receiving a pass](https://cdn.hockeycanada.ca/hockey-canada/Hockey-Programs/Coaching/u9-program/downloads/2022/coach-1%20-skills-and-key-teaching-points-e.pdf#page=27) treats the blade as a target. Pass to blade aims 1.2 m ahead of the initial stance, as in Puck Academy's built-in drills. Re-aim after moving the skater. The [IHS drill maker](https://icehockeysystems.com/drill-maker) inspired the pass line.
- [IHS shooting progression](https://icehockeysystems.com/hockey-drills/shooting-warm-up-progression) and [shooting off a pass](https://www.icehockeysystems.com/hockey-drills/shooting-pass-point) build toward a quick release under pressure. The starting setups keep the shooting lane constant while adding a lateral feed, then a backchecker. The 36 km/h feed and 6 s / 4 s clocks are editable game defaults. A goal requires stick contact. There is no one-touch requirement.

## What the pieces can do (measured in the real game, bot on the server, 7.5 m/s)
- Obstacles: up to 0.6 m you go straight over, 0.9 to 1.5 m needs a jump, 1.8 m and up can't be passed. So the hurdle is 1 m and walls are 2 m.
- Headroom: 1.4 and 1.7 m block you, 2 m is enough.
- The server does the physics, so it needs the colliders; players need the visuals.

## Untested
- Likes, and Popular/New with real courses in them. A private item never shows up there, so this needs the first public course.
- What someone without the mod sees on a server with a course up. They collide with nothing of it on their own PC; the server still does the physics.
- The curved wall in play. (The puck gap works: the puck slides under, you jump over.)
- Shot packs: a person playing one.
