// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace PuckControl
{
    internal enum RunState { Idle, Ready, Running, Result }

    /// <summary>Reps and shots start when you do: no countdown, no freeze. Turning (A/D), free look and the stick
    /// resting on the puck don't count, so you can look around first. Skating, drifting off the spot or actually
    /// moving the puck (0.3 m) does.</summary>
    internal sealed class StartGate
    {
        /// <summary>Headless checks only: start this many seconds after the puck is placed, like the old countdown.</summary>
        internal static float AutoStartAfter = -1f;
        /// <summary>The stick swings back into place after a teleport: keep the puck frozen until it has.</summary>
        const float SettleTime = 0.4f;

        float placedAt;
        bool armed, released;
        Vector3 anchor;

        /// <summary>New spot. Skate keys still held from the last rep must be let go once before they count, so you
        /// always get to see the new spot.</summary>
        public void Reset() { armed = false; released = false; }

        /// <summary>Call once the (frozen) puck is spawned.</summary>
        public void Placed() => placedAt = Time.time;

        public bool Moved(Player p, Vector3 start, Puck puck)
        {
            if (!puck) return false;
            if (AutoStartAfter >= 0f) return Time.time >= placedAt + AutoStartAfter;
            var input = p.PlayerInput;
            bool skating = input && (Mathf.Abs(input.MoveInput.ServerValue.y) > 0.1f || input.SprintInput.ServerValue);
            if (!skating) armed = true;
            if (Time.time < placedAt + SettleTime) return false;
            if (!released) { puck.Server_Unfreeze(); anchor = puck.transform.position; released = true; }
            if (skating && armed) return Started("skating");
            float off = Pack.Flat(p.PlayerBody.transform.position - start).magnitude;
            if (off > 0.6f) return Started($"moved off the spot ({off:0.00} m)");
            float moved = Pack.Flat(puck.transform.position - anchor).magnitude;
            if (moved > 0.3f) return Started($"puck moved {moved:0.00} m");
            return false;
        }

        static bool Started(string why) { Debug.Log("[PuckControl] start: " + why); return true; }

        /// <summary>Where to drop the puck so it isn't on top of the resting blade: a puck spawned inside the blade
        /// gets shoved out when it unfreezes (measured: 1.7 m/s) and would start the clock with nobody touching it.</summary>
        public static Vector3 ClearOfBlade(Vector3 want, Stick stick)
        {
            const float Clear = 0.55f;
            if (!stick) return want;
            Vector3 d = Pack.Flat(want - stick.BladeHandlePosition);
            if (d.magnitude >= Clear) return want;
            if (d.sqrMagnitude < 1e-4f) d = Vector3.forward;
            return stick.BladeHandlePosition + d.normalized * Clear;
        }
    }

    /// <summary>Server side: one player's drill reps. Places them, resets the puck, judges gates, cones, lane and
    /// dribbles. What the player sees (markers, HUD, medals) is drawn by their own client from the session's state
    /// messages; see View.</summary>
    internal sealed class Runner
    {
        const float PuckDelay = 0.35f;   // let the old puck despawn first
        const float ConeHitRadius = 0.4f;
        const float RepTimeout = 90f, CourseTimeout = 300f;
        /// <summary>Result banner time before the next rep (the client shows the banner for as long).</summary>
        public const float ClearPause = 2.6f, FailPause = 1.8f;
        /// <summary>Puck this far from both your stick and your body for AbandonTime = you've left it behind: the rep
        /// restarts. Generous on purpose: a loose puck never costs a medal, this only ends reps nobody is playing.</summary>
        const float AbandonDistance = 6f, AbandonTime = 3f, AbandonFar = 15f;

        /// <summary>Headless checks: the drills of this process's own player (see Sessions.Mine).</summary>
        public static Runner Instance => Sessions.Mine?.Drills;

        public RunState State { get; private set; }
        /// <summary>Which of the mod's own drills, -1 while it's a course.</summary>
        public int DrillIndex { get; private set; } = -1;
        public Drill Drill { get; private set; }
        public Layout Layout { get; private set; }
        public int GatesPassed { get; private set; }
        public int ConesHit { get; private set; }
        public int Dribbles => dribbles.Count;
        public float Elapsed => State == RunState.Running ? Time.time - startTime : lastTime;
        public bool LastSuccess { get; private set; }
        public string LastReason { get; private set; }
        /// <summary>Self-test only: the player standing in for this process's own client (a bot on the dedicated server).</summary>
        internal static Player TestPlayer;
        internal Puck CurrentPuck => puck;
        internal NetInfo Net => session.Net;
        internal IEnumerable<int> HitCones => hitCones;

        readonly Session session;
        Player player => session.Player;
        Frame frame;
        Puck puck;
        readonly HashSet<int> hitCones = new HashSet<int>();
        float puckSpawnTime, startTime, lastTime, resultUntil, offStickFor;
        bool puckPlaced;
        readonly StartGate gate = new StartGate();
        readonly DribbleCounter dribbles = new DribbleCounter();
        /// <summary>Self-test only: treat the stick as always on the puck (the bot's stick can't be steered).</summary>
        internal static bool TestStickTouching;
        Vector3 prevPuck;
        PackShot Stage => Drill?.Course?.Stage;
        public int Rep { get; private set; }
        float banked;
        int bankedCones;
        bool advance, touched;
        float returnedAt;
        public bool Receiving => Stage != null && returnedAt >= 0;


        public Runner(Session s) { session = s; }

        // ---------- public control ----------

        public bool Begin(int index, out string error)
        {
            error = null;
            if (index < 0 || index >= Pack.Drills.Count) { error = "No such drill."; return false; }
            if (!Ready(out error)) return false;
            if (session.PickNet() == null) { error = "Couldn't find a net on this rink."; return false; }
            DrillIndex = index;
            Drill = Pack.Drills[index];
            frame = new Frame(Net);
            Layout = Pack.BuildLayout(Drill, frame);
            BeginRep();
            return true;
        }

        /// <summary>A course somebody built: its pieces go up on the ice first. (Shot packs: see Shooter.)</summary>
        public bool BeginCourse(Course c, out string error)
        {
            if (c.Why != null) { error = "This course isn't finished: " + c.Why.ToLowerInvariant() + "."; return false; }
            if (!Ready(out error)) return false;
            var f = CourseRules.MakeFrame();
            if (f == null) { error = "Couldn't find a net on this rink."; return false; }
            if (!CourseHost.Put(c.At(0), f, session, out error)) return false;
            Rep = bankedCones = 0;
            banked = 0;
            advance = false;
            session.Net = CourseRules.NetOf(c, f);
            DrillIndex = -1;
            Drill = c.ToDrill();
            frame = f;
            Layout = Drill.Build(f);
            BeginRep();
            return true;
        }

        bool Ready(out string error)
        {
            if (!Sessions.Allowed(out error)) return false;
            if (!Rink.Ensure()) { error = "No rink loaded yet."; return false; }
            if (!player || !player.PlayerBody || !player.Stick) { error = "Pick a team and a skater position first (P)."; return false; }
            if (session.Shooting.State != RunState.Idle) session.Shooting.Stop();
            return true;
        }

        public void Retry()
        {
            if (Drill != null) BeginRep();
        }

        public bool Next(out string error)
        {
            if (Drill?.Course != null) { error = "Pick the next course in the menu."; return false; }
            int i = DrillIndex < 0 ? 0 : (DrillIndex + 1) % Pack.Drills.Count;
            return Begin(i, out error);
        }

        public void Stop()
        {
            if (State == RunState.Idle) return;
            DespawnDrillPuck();
            if (player && player.PlayerBody) player.PlayerBody.Server_Unfreeze();
            State = RunState.Idle;
            DrillIndex = -1;
            Drill = null;
            Layout = null;
        }

        // ---------- rep flow ----------

        void BeginRep()
        {
            if (!player || !player.PlayerBody) { Stop(); return; }
            if (Stage != null && advance)
            {
                advance = false;
                var c = Drill.Course;
                if (++Rep >= Stage.Reps)
                {
                    Rep = 0;
                    int next = (c.StageIndex + 1) % c.Shots.Count;
                    if (next == 0) { banked = 0; bankedCones = 0; }
                    if (!CourseHost.Put(c, frame, session, out string why, next)) { Stop(); session.Say(why); return; }
                    session.Net = CourseRules.NetOf(c, frame);
                    Drill = c.ToDrill();
                    Layout = Drill.Build(frame);
                }
            }
            touched = false; returnedAt = -1f;
            Session.ClearIce(puck);
            puck = null;
            puckPlaced = false; gate.Reset();

            Vector3 start = Layout.Start;
            start.y = player.PlayerBody.StandOn(Rink.IceY);
            player.PlayerBody.Server_Teleport(start, Quaternion.LookRotation(Layout.Facing, Vector3.up));
            player.PlayerBody.Server_SetStamina(1f);   // every rep starts rested

            if (Drill.Course != null) CourseHost.Restart(session);
            GatesPassed = 0; ConesHit = 0; dribbles.Reset(); offStickFor = 0f;
            hitCones.Clear();

            puckSpawnTime = Time.time + PuckDelay;
            State = RunState.Ready;
            if (Stage == null || banked == 0)
                session.Emit(new Msg { t = "attempt", id = Drill.Id });
        }

        public void Tick()
        {
            if (State == RunState.Idle) return;
            if (!Sessions.Allowed(out _)) { Stop(); return; }
            if (!player || !player.PlayerBody || !player.Stick) { Stop(); return; }

            switch (State)
            {
                case RunState.Ready: TickReady(); break;
                case RunState.Running: TickRunning(); break;
                case RunState.Result:
                    if (Time.time >= resultUntil) BeginRep();
                    break;
            }
        }

        void TickReady()
        {
            if (!puckPlaced && Time.time >= puckSpawnTime)
            {
                // Straight in front of the start spot. Not at the blade: right after a teleport the stick is still
                // swinging back into place, so its position is unreliable (measured ~3.5 m off in the self-test).
                Vector3 p = Stage?.Puck is Item feed ? frame.P(feed.Z, feed.X)
                    : StartGate.ClearOfBlade(Layout.Start + Layout.Facing * 1.5f, player.Stick);
                p.y = Rink.IceY + 0.05f;
                puck = Session.SpawnPuck(p);
                puckPlaced = true;
                gate.Placed();
            }
            if (!puckPlaced) return;
            if (!puck) { Fail("Puck didn't spawn - press retry"); return; }
            if (!gate.Moved(player, Layout.Start, puck)) return;
            puck.Server_Unfreeze();
            if (Stage?.Puck is Item feedPuck && feedPuck.V > 0f)
                puck.Rigidbody.linearVelocity = CourseRules.Way(frame, feedPuck.R) * feedPuck.V;
            prevPuck = puck.transform.position;
            startTime = Time.time;
            if (TestPlayer) Debug.Log($"[PuckControl] go: body {player.PlayerBody.transform.position} blade {player.Stick.BladeHandlePosition} puck {puck.transform.position}");
            State = RunState.Running;
        }

        void TickRunning()
        {
            if (!puck || !puck.IsSpawned) { Fail("The puck disappeared"); return; }
            Vector3 p = puck.transform.position;
            float dt = Time.deltaTime;

            var stage = Stage;
            if (stage != null)
            {
                if (Time.time - startTime > stage.Time) { Fail("Time’s up"); return; }
                if (Receiving)
                {
                    if (LastStickTouch(puck, player.Stick) > returnedAt)
                    {
                        GatesPassed++;
                        returnedAt = -1f;
                        touched = true;
                        dribbles.Resume();
                    }
                }
                else if (!touched) touched = LastStickTouch(puck, player.Stick) >= (stage.Puck?.V > 0 ? startTime : puckSpawnTime);
                // A long feed or a loose puck pickup can start well outside stick range.
                // Until the first touch only the stage timer runs. A feed cannot clear gates on its own.
                if (!touched)
                {
                    if (Layout.FinishInNet && Rink.InNet(Net, p)) Fail("Touch the puck before scoring");
                    prevPuck = p;
                    return;
                }
            }

            // 1. puck abandoned? (no scoring effect, it only ends a rep nobody is playing any more)
            float d = Mathf.Min(Pack.Flat(p - player.Stick.BladeHandlePosition).magnitude,
                                Pack.Flat(p - player.PlayerBody.transform.position).magnitude);
            offStickFor = d > AbandonDistance ? offStickFor + dt : 0f;
            bool passing = GatesPassed < Layout.Gates.Count && Layout.Gates[GatesPassed].ReturnSpeed > 0f;
            // A point shot can travel more than 15 m. Allow its flight, but keep the loose-puck timer.
            bool shooting = stage != null && Layout.FinishInNet && GatesPassed >= Layout.Gates.Count;
            if (!passing && (offStickFor > AbandonTime || !shooting && d > AbandonFar)) { Fail("Lost the puck - it got away from you for too long"); return; }

            // 2. gates, strictly in order
            if (GatesPassed < Layout.Gates.Count)
            {
                var g = Layout.Gates[GatesPassed];
                if (passing)
                {
                    if (ReturnPass(g, p)) { prevPuck = p; return; }
                }
                else if (Crosses(prevPuck, p, g.A, g.B)) GatesPassed++;
            }

            // 3. cones (no colliders: touching one just costs you gold)
            for (int i = 0; i < Layout.Cones.Count; i++)
            {
                if (hitCones.Contains(i) || Pack.Flat(p - Layout.Cones[i]).magnitude > ConeHitRadius) continue;
                hitCones.Add(i); ConesHit++;
            }

            if (stage != null && stage.ConeLimit >= 0 && ConesHit > stage.ConeLimit)
            { Fail(stage.ConeLimit == 0 ? "Keep clear of the cones" : "Too many cones hit"); return; }

            // 4. lane
            if (Layout.HasLane && OutOfLane(Layout, p)) { Fail("Left the lane - stay in the blue box"); return; }

            // 5. dribbles: sideways turnarounds of the puck across your body, made by your stick
            if (Layout.Dribbles > 0)
            {
                Transform body = player.PlayerBody.transform;
                Vector3 heading = Pack.Flat(body.forward).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, heading);
                float lateral = Vector3.Dot(Pack.Flat(p - body.position), right);
                if (dribbles.Feed(lateral, LastStickTouch(puck, player.Stick), Time.time)) session.Emit(new Msg { t = "pulse" });
            }

            prevPuck = p;

            // 6. finish
            bool gatesDone = GatesPassed >= Layout.Gates.Count;
            if (Layout.FinishInNet)
            {
                if (Rink.InNet(Net, p))
                {
                    if (!gatesDone) Fail("Scored, but you skipped a gate");
                    else if (Dribbles < Layout.Dribbles) Fail($"Only {Dribbles}/{Layout.Dribbles} dribbles");
                    else Succeed();
                    return;
                }
            }
            else if (gatesDone)
            {
                if (Layout.Dribbles > 0 && Dribbles < Layout.Dribbles) Fail($"Only {Dribbles}/{Layout.Dribbles} dribbles - push it side to side with your stick");
                else Succeed();
                return;
            }

            if (Time.time - startTime > (Drill.Course != null ? CourseTimeout : RepTimeout)) Fail("Out of time");
        }

        // A give-and-go needs a pass from outside the ring, then a new touch on the return.
        // Sweep the puck segment so a hard pass can't jump over the target between frames.
        bool ReturnPass(Gate g, Vector3 p)
        {
            Vector3 path = Pack.Flat(p - prevPuck);
            if (path.sqrMagnitude < 1e-9f || p.y - Rink.IceY > 0.55f) return false;
            Vector3 to = Pack.Flat(g.Ideal - prevPuck);
            float u = Mathf.Clamp01(Vector3.Dot(to, path) / path.sqrMagnitude);
            if (to.magnitude < CourseRules.CatchRadius || (to - path * u).magnitude > CourseRules.CatchRadius) return false;
            Vector3 aim = Pack.Flat(player.Stick.BladeHandlePosition - p);
            if (Pack.Flat(g.Ideal - player.PlayerBody.transform.position).magnitude < 2.5f || aim.magnitude < 0.5f) return false;
            puck.Rigidbody.linearVelocity = aim.normalized * g.ReturnSpeed;
            returnedAt = Time.time;
            touched = false;
            offStickFor = 0;
            return true;
        }

        /// <summary>The medal is the client's to award (it holds the records); the server reports the time and cones.</summary>
        void Succeed()
        {
            lastTime = Time.time - startTime;
            LastSuccess = true;
            int cones = ConesHit;
            if (Stage != null)
            {
                advance = true;
                banked += lastTime;
                bankedCones += cones;
                var c = Drill.Course;
                if (Rep + 1 < Stage.Reps || c.StageIndex + 1 < c.Shots.Count)
                {
                    LastReason = Rep + 1 < Stage.Reps ? $"Rep {Rep + 1}/{Stage.Reps}" : $"Stage {c.StageIndex + 1} clear";
                    session.Emit(new Msg { t = "banner", title = LastReason, sub = $"{lastTime:0.0}s  ·  {banked:0.0}s total", secs = 1.5f });
                    End(1.5f);
                    return;
                }
                lastTime = banked;
                cones = bankedCones;
            }
            LastReason = Pack.MedalFor(Drill, lastTime, cones).ToString();
            session.Emit(new Msg { t = "drill", id = Drill.Id, ok = true, time = lastTime, cones = cones, gates = GatesPassed });
            End(ClearPause);
        }

        void Fail(string why)
        {
            lastTime = Time.time - startTime;
            LastSuccess = false; LastReason = why;
            session.Emit(new Msg { t = "drill", id = Drill.Id, ok = false, why = why, time = lastTime });
            if (player && player.PlayerBody && player.Stick)
                Debug.Log($"[PuckControl] fail '{why}' body {player.PlayerBody.transform.position} blade {player.Stick.BladeHandlePosition} puck {(puck ? puck.transform.position.ToString() : "none")} start {Layout?.Start}");
            End(FailPause);
        }

        void End(float pause)
        {
            State = RunState.Result;
            resultUntil = Time.time + pause;
            if (puck) puck.Server_Freeze();
            if (player && player.PlayerBody) player.PlayerBody.Server_Unfreeze();
        }

        void DespawnDrillPuck()
        {
            Game.Despawn(puck);
            puck = null;
        }

        /// <summary>When the stick last touched the puck. "Now" while it's resting on it; otherwise the time of the last
        /// stick hit (every hit counts, even one shorter than a frame).</summary>
        internal static float LastStickTouch(Puck puck, Stick stick)
        {
            if (TestStickTouching) return Time.time;
            if (puck.CollisionReporter && puck.CollisionReporter.IsTouching(stick.gameObject)) return Time.time;
            return StickTouches.Of(puck).Last(stick);
        }

        // ---------- geometry ----------

        /// <summary>Does the puck's path this frame (p0 -> p1) cross the gate segment a-b? Flat XZ test.</summary>
        internal static bool Crosses(Vector3 p0, Vector3 p1, Vector3 a, Vector3 b)
        {
            float d0 = Side(a, b, p0), d1 = Side(a, b, p1);
            if (d0 * d1 > 0f || (d0 == 0f && d1 == 0f)) return false;
            float e0 = Side(p0, p1, a), e1 = Side(p0, p1, b);
            return e0 * e1 <= 0f;
        }

        static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);

        internal static bool OutOfLane(Layout Layout, Vector3 p)
        {
            Vector3 ab = Pack.Flat(Layout.LaneB - Layout.LaneA);
            float len = ab.magnitude;
            Vector3 dir = ab / len;
            Vector3 ap = Pack.Flat(p - Layout.LaneA);
            float along = Vector3.Dot(ap, dir);
            if (along < -2f || along > len + 2f) return false;
            float across = Mathf.Abs(Vector3.Cross(dir, ap).y);
            return across > Layout.LaneHalfWidth + 0.4f;
        }

        internal static Player LocalPlayer()
        {
            if (TestPlayer) return TestPlayer;
            return PlayerRegistry.LocalPlayer;
        }
    }
}
