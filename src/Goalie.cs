// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PuckControl
{
    internal enum GoalieLevel { Easy, Normal, Hard }

    /// <summary>What separates an easy goalie from a hard one: how late it sees the puck, how badly it reads a shot,
    /// how far it comes out, how long it stays down once it commits, and how keen it is to leave the net for a loose puck.</summary>
    internal sealed class GoalieSkill
    {
        public float Reaction, ReadErrorDeg, MaxDepth, Commit;
        /// <summary>Loose pucks: how far from the goal line it goes, the head start (s) it wants over the nearest
        /// skater, and how long the puck has to lie there before it moves.</summary>
        public float PlayRange, PlayMargin, PlayDelay;
        /// <summary>How far off the angle it tends to stand (m, one sigma).</summary>
        public float AngleError;
        /// <summary>Reads a pass: plays the receiver's angle and pushes across while the pass is on its way, not on the shot.</summary>
        public bool ReadsPass;
        public static GoalieSkill For(GoalieLevel l) =>
            l == GoalieLevel.Easy ? new GoalieSkill { Reaction = 0.30f, ReadErrorDeg = 6f, MaxDepth = 1.3f, Commit = 0.8f, PlayRange = 3.5f, PlayMargin = 1.2f, PlayDelay = 0.8f, AngleError = 0.3f }
            : l == GoalieLevel.Normal ? new GoalieSkill { Reaction = 0.20f, ReadErrorDeg = 4.5f, MaxDepth = 1.8f, Commit = 0.6f, PlayRange = 5f, PlayMargin = 0.8f, PlayDelay = 0.4f, AngleError = 0.38f, ReadsPass = true }
            : new GoalieSkill { Reaction = 0.13f, ReadErrorDeg = 1.5f, MaxDepth = 2.2f, Commit = 0.45f, PlayRange = 6.5f, PlayMargin = 0.5f, PlayDelay = 0.15f, ReadsPass = true };
    }

    /// <summary>
    /// A goalie that plays on the same inputs a human goalie has (turn, forward/back, drop, push, stick), so it
    /// can't do anything a player can't, and it syncs to clients like any other player. Modelled on how good human
    /// goalies play Puck: stand at the top of the crease, square to the puck, stick flat out in front; move by turning
    /// and pushing forward/back (there is no sidestep key), drop into the butterfly only for the shot, swipe the
    /// stick at low shots wide of the pads, and get back up. Runs on the server, every
    /// physics tick. Layers: pick the puck that matters, stay on its angle at the right depth, read the shot, pick a
    /// save, and when a puck lies loose with nobody near, go out and shoot it away.
    /// </summary>
    internal sealed class GoalieBrain : BotBrain
    {
        public GoalieSkill Skill;
        public GoalieLevel Level;
        public NetInfo Net;
        /// <summary>Tests: drive the inputs by hand instead.</summary>
        public bool Manual;

        // What the goalie "sees": the tracked puck, Reaction seconds ago. Sized from the tick rate (EnsureBuf).
        int Buf = 64;
        Vector3[] seenPos = new Vector3[64], seenVel = new Vector3[64];
        int head, filled;
        Puck tracked;
        float nextScanAt;
        PlayerBody placedBody;

        // Save state.
        float downUntil, saveUntil, misreadDeg, nextPushAt, angleOff, nextAngleRoll;
        Vector3 readDir;   // the shot direction the current read was made on (a deflection makes a new read)
        float spin, turnMult = 1f;   // my yaw rate (rad/s, + = clockwise from above) and the game's turn multiplier (x2 sliding)
        bool reading, sawThreat, idleSkip;
        int pushPending, legs;   // legs: the forward/back key I'm skating on (+1 W, -1 S)
        readonly System.Random rng;

        // Loose puck: the one it could go and shoot away, and how close the nearest other skater is to it.
        Puck loose;
        float rivalDist, looseSince, strikeUntil, playCooldown;
        bool trackedLive, playing;
        int playSide, strikes, detourSide;
        bool rejoin;   // just came round the net, still skating back in
        Vector3 strikeAt, vel;   // vel: my own flat velocity this tick
        /// <summary>Tests: where the puck-play logic stopped this tick, the last save decision, the first sight of the last shot.</summary>
        public int DbgPlay;
        public float DbgMiss, DbgH, DbgT, DbgAt; public int DbgSide; public bool DbgPush, DbgThreat, DbgDown; public float DbgSeenAt, DbgSeenMiss, DbgSeenT, DbgSeenOff; public Vector3 DbgTarget; public bool DbgReadPass; public static System.Text.StringBuilder DbgTicks;

        // measured: the "Crease" zone is a half disc, radius 2.5 m, centred 0.29 m out from the mouth (top of the crease 2.8 m out)
        const float CreaseR = 2.5f, CreaseOff = 0.29f;
        const float ExitDeg = 22f;   // measured: a straight forward sweep sends the puck this far to the right of the body's facing (left-handed stick)

        public static long Ticks;
        public static double TickMs;
        static readonly Stopwatch watch = new Stopwatch();

        public GoalieBrain(GoalieLevel level, int seed)
        {
            Level = level; Skill = GoalieSkill.For(level); rng = new System.Random(seed);
        }

        public override void Tick(in BotContext context, BotInputDriver d)
        {
            if (Manual) return;
            watch.Restart();
            try { Think(context, d); }
            finally { watch.Stop(); Ticks++; TickMs += watch.Elapsed.TotalMilliseconds; }
        }

        void Think(in BotContext context, BotInputDriver d)
        {
            var player = d.Player; var body = player.PlayerBody; var input = player.PlayerInput;
            if (!body) return;
            if (Net == null)
            {
                if (!Rink.Ensure() || !context.HasHomePosition) return;
                Net = Nearest(context.HomePosition);
            }
            Vector3 inward = -Net.Out;   // from the goal line toward the ice
            if (body != placedBody)
            {   // the game spawns the body at the goalie's faceoff spot: start in the crease instead of skating there
                placedBody = body;
                Vector3 at = Pack.Flat(Net.Mouth) + inward * 0.6f; at.y = body.transform.position.y;
                Debug.Log($"[PuckControl] Goalies: {player.Username} placed in net ({Pack.Flat(body.transform.position - at).magnitude:F1} m from its spawn)");
                body.Server_Teleport(at, Quaternion.LookRotation(inward, Vector3.up));
                return;
            }
            var tf = body.transform;
            Vector3 me = Pack.Flat(tf.position);
            Vector3 mouth = Pack.Flat(Net.Mouth);
            float now = Time.fixedTime, dt = Time.fixedDeltaTime;

            EnsureBuf(dt);
            bool hot = false;
            if ((object)tracked != null && tracked)
            {
                head = (head + 1) % Buf;
                seenPos[head] = tracked.transform.position; seenVel[head] = tracked.Rigidbody.linearVelocity;
                if (filled < Buf) filled++;
                hot = Vector3.Dot(seenVel[head], Net.Out) > 5f;
            }
            // Nothing coming and nothing in progress: think every other tick (the inputs hold in between). That
            // halves the cost for most of a game; a shot on its way, a save or a clear gets every tick.
            if (!hot && !sawThreat && pushPending == 0 && now >= downUntil && now >= strikeUntil && (idleSkip = !idleSkip)) return;
            if (now >= nextScanAt) { Scan(player, me, mouth, inward, now); nextScanAt = now + 0.04f; }
            Vector3 fwd = Pack.Flat(tf.forward).normalized;
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            vel = Pack.Flat(body.Rigidbody.linearVelocity);
            spin = body.Rigidbody.angularVelocity.y; turnMult = body.Movement ? Mathf.Max(0.5f, body.Movement.TurnMultiplier) : 1f;
            input.BladeAngleInput.ServerValue = 0;
            if (!tracked || filled == 0)
            {   sawThreat = false;
                // nothing to watch: top of the crease, square to the ice, but still tidy up a puck lying close
                downUntil = saveUntil = 0f; reading = false;
                input.ExtendLeftInput.ServerValue = input.ExtendRightInput.ServerValue = false;
                if (!Play(player, body, input, me, fwd, right, mouth, inward, now, canLeave: true))
                {
                    Hold(input, body, me, fwd, mouth + inward * 0.9f, inward, false);
                    ReadyStick(player, input, me, fwd, right, 0f);
                }
                input.LookAngleInput.ServerValue = new Vector2(20f, 0f);
                return;
            }

            int lag = Mathf.Clamp(Mathf.RoundToInt(Skill.Reaction / dt), 0, Mathf.Min(filled, Buf) - 1);
            int i = (head - lag + Buf) % Buf;
            float R = lag * dt;
            Vector3 v = seenVel[i];
            Vector3 p = seenPos[i] + v * R + 0.5f * Physics.gravity * R * R * (seenPos[i].y - Rink.IceY > 0.1f ? 1f : 0f);
            if (p.y - Rink.IceY > 0.1f) v += Physics.gravity * R;
            if (p.y < Rink.IceY) { p.y = Rink.IceY; if (v.y < 0f) v.y = 0f; }   // it landed in the reaction window
            Vector3 pf = Pack.Flat(p), vf = Pack.Flat(v);
            Vector3 rel = pf - mouth;
            float along = Vector3.Dot(rel, inward), lat = Vector3.Dot(rel, Net.Right);

            // A pass: going across, and not on net. It'll be shot from where the receiver picks it up, so play that
            // angle now (a real goalie moves on the pass, not the shot). Not reading passes: lead it a moment.
            float vLat = Vector3.Dot(vf, Net.Right), vOut = Vector3.Dot(vf, Net.Out);
            bool pass = Mathf.Abs(vLat) > 3f && along >= 0.6f && (vOut < 0.5f || Mathf.Abs(lat + vLat * along / vOut) > Net.HalfWidth + 0.6f);
            // the receiver drops off the "ahead of the puck" test as it reaches him: keep the read for the rest of the pass
            bool readPass = false;
            if (pass && Skill.ReadsPass)
            {
                if (Receiver(pf, vf, out var at)) { passTo = at; passUntil = now + 0.3f; readPass = true; }
                else readPass = now < passUntil;
            }
            else passUntil = 0f;
            Vector3 ap = readPass ? passTo : pass ? pf + vf * 0.25f : pf;   // the puck as the angle is played

            // 1. Where to stand: on the line that splits the two posts as the puck sees them (the centre line gives
            //    away the short side from a sharp angle), out toward the puck by a depth that grows with its distance.
            Vector3 target;
            if (along < 0.6f)
                target = mouth + Net.Right * Mathf.Sign(lat) * (Net.HalfWidth - 0.35f) + inward * 0.3f;   // seal the post
            else
            {
                float aAlong = Mathf.Max(0.6f, Vector3.Dot(ap - mouth, inward));
                Vector3 toL = (mouth - Net.Right * Net.HalfWidth - ap).normalized, toR = (mouth + Net.Right * Net.HalfWidth - ap).normalized;
                Vector3 bis = (toL + toR).normalized;                       // from the puck into the net
                float tLine = aAlong / Mathf.Max(0.05f, Vector3.Dot(bis, Net.Out));
                Vector3 onLine = ap + bis * tLine;                          // where that line meets the goal line
                // out to the top of the crease, square: the further out, the less net the shooter sees. Back in as
                // the puck comes close (can't be walked around), and never past the crease's edge (a sharp angle).
                float depth = Mathf.Lerp(1f, Skill.MaxDepth, Mathf.Clamp01((Pack.Flat(ap - mouth).magnitude - 3f) / 6f));
                // depth by threat: all the way out only when the puck is the only threat. A pass across the slot: back
                // in toward the posts, so the push to the new angle is short; somebody else open in the slot: part way.
                if (backdoor) depth = Mathf.Min(depth, 1f);
                else if (option) depth = Mathf.Min(depth, 1.3f);
                depth = Mathf.Min(Mathf.Lerp(depth, 0.7f, Mathf.Clamp01((Mathf.Abs(vLat) - 3f) / 5f)), tLine - 0.6f);
                target = onLine - bis * depth + Net.Right * angleOff;
                Vector3 cc = mouth + inward * CreaseOff, fromC = target - cc;
                if (fromC.magnitude > CreaseR - 0.35f) target = cc + fromC.normalized * (CreaseR - 0.35f);
                float out_ = Vector3.Dot(target - mouth, inward);
                if (out_ < 0.45f) target += inward * (0.45f - out_);
            }
            DbgTarget = target; DbgReadPass |= readPass;

            // 2. Read the shot: is it coming at the net, where, and when does it reach me?
            float speed = vf.magnitude, toward = Vector3.Dot(vf, Net.Out);
            bool threat = false; float offRight = 0f, miss = 99f, hAtMe = 0f, tMe = 99f; Vector3 cross = me;
            if (toward > 5f && along > 0.2f)
            {
                if (!reading || Vector3.Angle(vf, readDir) > 12f) { reading = true; misreadDeg = Gauss() * Skill.ReadErrorDeg; readDir = vf; }   // a deflection is a new read
                Vector3 dir = Quaternion.AngleAxis(misreadDeg, Vector3.up) * (vf / speed);
                float tGoal = along / Vector3.Dot(dir * speed, Net.Out);
                float hitLat = lat + Vector3.Dot(dir, Net.Right) * speed * tGoal;
                float hitY = p.y - Rink.IceY + v.y * tGoal + 0.5f * Physics.gravity.y * tGoal * tGoal;
                if (Mathf.Abs(hitLat) < Net.HalfWidth + 0.3f && hitY < Net.Height + 0.3f)
                {
                    float s = Vector3.Dot(me - pf, dir);
                    if (s > -0.3f)
                    {
                        threat = true;
                        cross = pf + dir * Mathf.Max(s, 0f);
                        Vector3 off = cross - me;
                        offRight = Vector3.Dot(off, right); miss = off.magnitude;
                        tMe = Mathf.Max(s, 0f) / speed;
                        hAtMe = p.y - Rink.IceY + v.y * tMe + 0.5f * Physics.gravity.y * tMe * tMe;
                        if (!DbgThreat) { DbgThreat = true; DbgSeenAt = now; DbgSeenMiss = miss; DbgSeenT = tMe; DbgSeenOff = offRight; DbgDown = now < downUntil; }
                    }
                }
            }
            else { reading = false; DbgThreat = false; }

            sawThreat = threat;

            // 3. Pick a save. Once down, stay down for Commit seconds: a fake can beat it, like a real goalie.
            //    low: butterfly, push across if the pads can't reach (no pad extension: good goalies don't use it).
            //    high: stand if it's into the chest, else push: the body stays tall enough when down (~1.6 m).
            //    A push slides ~1.5 m, so it waits until the slide by impact roughly matches the gap.
            if (threat && now >= saveUntil && tMe < 0.6f && miss < 1.7f)
            {
                bool high = hAtMe > 0.45f;
                int side = offRight > 0f ? 1 : -1;
                bool push = high ? miss > 0.45f : miss > 0.9f;
                float need = high ? miss : miss - 0.6f;   // centre of the body to the line, or the lead pad's edge
                if (high && !push) { }                     // chest save: stay up
                else if (!push || PushTravel(tMe) <= need + 0.25f || tMe < 0.1f)
                {
                    saveUntil = now + Skill.Commit; downUntil = Mathf.Max(downUntil, saveUntil);
                    DbgMiss = miss; DbgH = hAtMe; DbgT = tMe; DbgSide = side; DbgPush = push; DbgAt = now;
                    if (push && pushPending == 0)
                    {
                        input.SlideInput.ServerValue = true;   // the game only dashes while sliding
                        pushPending = side; nextPushAt = now + 0.5f;
                    }
                }
            }
            // A pass across: the angle moved further than snaking covers in time, so push across on the pads
            // (standing: a T-push; already down: a butterfly slide). The push goes along the body's side, and turning
            // is slow in this game (~80 deg/s standing), so it pushes the way it faces and turns to the puck in the
            // slide (twice as fast down). Costs stamina, so only for real gaps. On a read pass it goes as soon as the
            // pass is seen and for a smaller gap: after the catch there's only the shot's flight left (~0.1 s on hard).
            // It stays down through the catch and the shot, but can still make the save (saveUntil isn't set).
            if (!threat && pushPending == 0 && now >= nextPushAt && along >= 0.6f && rel.sqrMagnitude < 144f && Vector3.Dot(me - mouth, inward) > 0.2f && body.Stamina > 0.3f && (!playing || now < downUntil))
            {
                float gap = Vector3.Dot(target - me, right);
                if (Mathf.Abs(gap) > (readPass ? 0.45f : now < downUntil ? 0.6f : 0.8f) && Mathf.Abs(Vector3.Dot(fwd, inward)) > 0.4f)
                {
                    pushPending = gap > 0f ? 1 : -1; nextPushAt = now + 0.45f;
                    downUntil = Mathf.Max(downUntil, now + 0.65f);
                    input.SlideInput.ServerValue = true;
                }
            }
            bool down = now < downUntil;
            bool dashed = false;
            if (pushPending != 0 && body.IsSliding)
            {
                if (pushPending > 0) body.DashRight(); else body.DashLeft();
                pushPending = 0; dashed = true;
            }
            if (DbgTicks != null)
            {   Vector3 mr = me - mouth;
                DbgTicks.AppendLine($"    t {now:0.00} me {Vector3.Dot(mr, Net.Right):+0.00;-0.00}/{Vector3.Dot(mr, inward):0.00} face {Vector3.SignedAngle(inward, fwd, Vector3.up):0} spin {spin:+0.00;-0.00} pass {pass} read {readPass} ap {Vector3.Dot(ap - mouth, Net.Right):+0.0;-0.0}/{Vector3.Dot(ap - mouth, inward):0.0} gapR {Vector3.Dot(target - me, right):+0.00;-0.00} pend {pushPending} dash {dashed} down {down} slide {body.IsSliding} sta {body.Stamina:0.00} thr {threat} puck {lat:+0.0;-0.0}/{along:0.0}");
            }
            bool stickBusy = false;
            if (down)
            {
                playing = false;
                input.SlideInput.ServerValue = true;
                input.ExtendLeftInput.ServerValue = input.ExtendRightInput.ServerValue = false;
                input.MoveInput.ServerValue = new Vector2(TurnTo(fwd, ap - me), 0f);   // square to where it'll be shot from
                input.LateralLeftInput.ServerValue = input.LateralRightInput.ServerValue = false;
                input.StopInput.ServerValue = false; input.SprintInput.ServerValue = false;
                // a rebound lying in front of the pads: sweep it away without getting up
                stickBusy = !threat && Play(player, body, input, me, fwd, right, mouth, inward, now, canLeave: false);
            }
            else
            {
                input.ExtendLeftInput.ServerValue = input.ExtendRightInput.ServerValue = false;
                // 4. Nothing coming: a loose puck it can reach first gets shot away. With a live puck elsewhere it
                //    only sweeps what lies within the stick's reach.
                stickBusy = !threat && Play(player, body, input, me, fwd, right, mouth, inward, now, canLeave: !trackedLive || tracked == loose);
                if (!playing) Hold(input, body, me, fwd, target, ap - me, false);   // a read pass: square to the receiver (facing the puck instead trades near-side one-timers for far-side ones)
            }
            // stick: flat out in front (covers the five-hole), shaded a little toward the shot; a low shot going
            // wide of the pads gets the blade swiped across its path just before it arrives
            if (!stickBusy)
            {
                if (threat && hAtMe < 0.3f && tMe < 0.25f && miss > 0.35f && miss < 1.9f)
                {
                    Vector3 at = cross; at.y = Rink.IceY;
                    input.StickRaycastOriginAngleInput.ServerValue = SelfTest.GroundStick(player, at, 2.5f);
                }
                else ReadyStick(player, input, me, fwd, right, threat ? Mathf.Clamp(offRight, -0.3f, 0.3f) : 0f);
            }
            input.LookAngleInput.ServerValue = new Vector2(20f, Mathf.Clamp(Vector3.SignedAngle(fwd, pf - me, Vector3.up), -90f, 90f));
        }

        void ReadyStick(Player player, PlayerInput input, Vector3 me, Vector3 fwd, Vector3 right, float shade)
        {
            // Facing a live puck (carried or shot): ~0.9 m out, so the shaft lies low across the front like a human
            // goalie's, not stood up at the pads. Otherwise tucked to 0.45 m: a loose puck is then always beyond the
            // blade, and setting up to clear it never drags it back toward the net.
            bool outFront = tracked && trackedLive && !loose;
            Vector3 stickAt = me + fwd * (outFront ? 0.9f : 0.45f) + right * shade;
            stickAt.y = Rink.IceY;
            input.StickRaycastOriginAngleInput.ServerValue = SelfTest.GroundStick(player, stickAt, 2.5f);
        }

        /// <summary>
        /// Playing the puck. A loose, slow puck in front of the net, with no skater who'd get there first: skate out
        /// behind it, facing up ice and toward the boards on its side, blade on the ice behind it, then sweep the
        /// blade through it. Measured on the game's stick: puck 1 m ahead of the body, blade from 0.5 m behind to
        /// 1.5 m past -> 15-20 m/s, ~22 deg to the right of where the body faces.
        /// Returns true when it has the stick. Sets `playing` when it also has the legs (the caller must not Hold).
        /// canLeave false = sweep only what is already in reach.
        /// </summary>
        bool Play(Player player, PlayerBody body, PlayerInput input, Vector3 me, Vector3 fwd, Vector3 right, Vector3 mouth, Vector3 inward, float now, bool canLeave)
        {
            bool wasPlaying = playing; playing = false;
            if (now < strikeUntil)
            {   // follow through: blade to the far point, feet still
                input.StickRaycastOriginAngleInput.ServerValue = SelfTest.GroundStick(player, strikeAt, 2.5f);
                if (canLeave)
                {
                    playing = true;
                    input.MoveInput.ServerValue = Vector2.zero; input.StopInput.ServerValue = true; input.SprintInput.ServerValue = false;
                    input.SlideInput.ServerValue = false; input.LateralLeftInput.ServerValue = input.LateralRightInput.ServerValue = false;
                }
                DbgPlay = 1; return true;
            }
            if ((object)loose == null || now < playCooldown || !loose) { DbgPlay = 2; return false; }
            Vector3 lp = loose.transform.position, lv = Pack.Flat(loose.Rigidbody.linearVelocity);
            if (lp.y - Rink.IceY > 0.3f) { DbgPlay = 3; return false; }
            Vector3 q = Pack.Flat(lp);
            float along = Vector3.Dot(q - mouth, inward), lat = Vector3.Dot(q - mouth, Net.Right);
            float sp = lv.magnitude;
            if (sp > 6f)
            {   // it's gone: that was a clear, or somebody else's shot
                strikes = 0; playCooldown = now + 0.6f; loose = null;
                DbgPlay = 4; return false;
            }
            if (along < 1f || along > Skill.PlayRange + (wasPlaying ? 1f : 0f) || Mathf.Abs(lat) > 7f || sp > 3.5f || Vector3.Dot(lv, Net.Out) > 2f) { DbgPlay = 5; return false; }

            // In reach already? Puck in the box in front of the body, and the way it would leave is safe:
            // up ice, and not back across the slot.
            Vector3 dq = q - me;
            float f = Vector3.Dot(dq, fwd), r = Vector3.Dot(dq, right);
            Vector3 exit = Quaternion.AngleAxis(ExitDeg, Vector3.up) * fwd;
            float exitLat = Vector3.Dot(exit, Net.Right);
            bool safe = Vector3.Dot(exit, inward) > 0.35f && (Mathf.Abs(lat) < 1f || exitLat * Mathf.Sign(lat) > -0.25f);
            if (f > 0.8f && f < 1.3f && r > -0.45f && r < 0.12f && safe && sp < 2.5f)
            {
                if (BladeBehind(player, input, q, fwd) && vel.sqrMagnitude < 9f)
                {
                    strikeAt = q + fwd * 1.5f; strikeAt.y = Rink.IceY;
                    strikeUntil = now + 0.22f; strikes++;
                    if (strikes >= 4) { strikes = 0; playCooldown = now + 3f; }   // not getting it: leave it be for a while
                }
                playing = canLeave;
                if (playing) Brake(input);
                DbgPlay = 6; return true;
            }
            if (!canLeave) { DbgPlay = 7; return false; }

            if (!wasPlaying) playSide = lat > 0.5f ? 1 : lat < -0.5f ? -1 : 1;
            Vector3 clear = inward * 0.766f + Net.Right * (playSide * 0.643f);          // 40 deg off straight up ice, toward the boards
            Vector3 face = Quaternion.AngleAxis(-ExitDeg, Vector3.up) * clear;          // so the body faces a little inside of that
            // Worth leaving the net for? It has to lie there for a moment, and I have to beat the nearest skater to it.
            if (now - looseSince < Skill.PlayDelay) { DbgPlay = 8; return false; }
            Vector3 lead = q + lv * 0.3f;
            Vector3 stand = lead - face * 1.0f + Vector3.Cross(Vector3.up, face) * 0.15f;
            float standOut = Vector3.Dot(stand - mouth, inward);
            if (standOut < 0.25f) stand += inward * (0.25f - standOut);
            float tMine = (stand - me).magnitude / 2.2f + 0.5f;
            float tRival = Mathf.Max(0f, rivalDist - 1.5f) / 6.5f;
            if (tRival < tMine + (wasPlaying ? 0.1f : Skill.PlayMargin)) { DbgPlay = 9; return false; }
            playing = true;
            float gap = (stand - me).magnitude;
            Hold(input, body, me, fwd, stand, face, gap > 3f, skate: true);
            if (vel.magnitude > 1.2f + 1.2f * gap)
            {   // arrive slowly: running into the puck knocks it away
                input.StopInput.ServerValue = true; input.SprintInput.ServerValue = false;
                input.MoveInput.ServerValue = new Vector2(input.MoveInput.ServerValue.x, 0f);
            }
            DbgPlay = 10; return false;
        }

        /// <summary>Blade to the ice 0.5 m behind the puck (behind = against `dir`). True once it's there.</summary>
        static bool BladeBehind(Player player, PlayerInput input, Vector3 q, Vector3 dir)
        {
            Vector3 behind = q - dir * 0.5f; behind.y = Rink.IceY;
            input.StickRaycastOriginAngleInput.ServerValue = SelfTest.GroundStick(player, behind, 2.5f);
            return player.Stick && Pack.Flat(player.Stick.BladeHandlePosition - behind).sqrMagnitude < 0.06f;
        }

        void Brake(PlayerInput input)
        {
            input.MoveInput.ServerValue = Vector2.zero;
            input.StopInput.ServerValue = vel.sqrMagnitude > 0.05f;
            input.SprintInput.ServerValue = false; input.SlideInput.ServerValue = false;
            input.LateralLeftInput.ServerValue = input.LateralRightInput.ServerValue = false;
        }

        /// <summary>How far one push slides in t seconds (measured: 0.68 m at 0.15 s, 1.0 at 0.3 s, 1.47 total).</summary>
        static float PushTravel(float t) => 1.47f * (1f - Mathf.Exp(-t / 0.25f));

        /// <summary>
        /// Skate to `target` the way a human goalie has to: there's no sidestep key, only turn (A/D) and forward/back
        /// (W/S). It stays within 30 deg of square to `face` and, when the move is mostly sideways, snakes: turn a
        /// little one way and push W, the other way and push S; both carry it sideways and the forward/back cancels
        /// (big moves across the crease are pushes, not this). `skate` (going out for a puck): just turn and skate,
        /// backward when the target is behind it, and square up to `face` on arrival. Brakes before overshooting.
        /// </summary>
        void Hold(PlayerInput input, PlayerBody body, Vector3 me, Vector3 fwd, Vector3 target, Vector3 face, bool sprint, bool skate = false)
        {
            bool via = Detour(me, ref target);
            if (via) { skate = true; face = target - me; rejoin = true; }
            else if (rejoin)
            {   // round the net: keep skating it in (snaking from there would overshoot up ice), square up on arrival
                if (Pack.Flat(target - me).sqrMagnitude < 0.64f) rejoin = false; else skate = true;
            }
            input.SlideInput.ServerValue = false;
            input.LateralLeftInput.ServerValue = input.LateralRightInput.ServerValue = false;
            face.y = 0f; face = face.sqrMagnitude > 0.01f ? face.normalized : fwd;
            Vector3 side = new Vector3(face.z, 0f, -face.x);
            Vector3 dv = Pack.Flat(target - me), heading = face;
            float dist = dv.magnitude, y = 0f;
            bool stop = false;
            if (dist < 0.12f) { stop = vel.sqrMagnitude > 0.09f; legs = 0; }
            else
            {
                float closing = Vector3.Dot(vel, dv / dist);
                if (closing > 0f && closing * closing / (2f * 4f) > dist && !via) stop = true;   // braking distance at ~4 m/s^2 (not for a corner on the way)
                else if (skate && dist > 0.4f && vel.sqrMagnitude > 1.44f && Vector3.Angle(vel, dv) > 60f) stop = true;   // a sharp turn at speed: shed it first or it swings wide
                else
                {
                    float lon = Vector3.Dot(dv, face), lat = Vector3.Dot(dv, side), band = 0.12f;
                    bool far = skate && dist > 0.4f;
                    if (far) band = 0f;
                    if (lon > band) legs = 1; else if (lon < -band) legs = -1; else if (legs == 0) legs = 1;
                    // the heading that pushing on `legs` carries toward the target's side (S travels against it)
                    float yaw = Mathf.Clamp(Mathf.Atan2(lat * legs, Mathf.Abs(lon)) * Mathf.Rad2Deg, far ? -90f : -30f, far ? 90f : 30f);
                    heading = Quaternion.AngleAxis(yaw, Vector3.up) * face;
                    y = Vector3.Angle(fwd, heading) > 40f ? 0f : legs;   // still swinging round: pushing now goes the wrong way
                    if (!far && Mathf.Abs(lon) <= band && Mathf.Abs(lat) < 0.2f) { y = 0f; heading = face; stop = vel.sqrMagnitude > 0.09f; }   // close enough
                    if (dist < 0.5f && closing > 1.5f) y = 0f;   // coast in
                }
            }
            input.MoveInput.ServerValue = new Vector2(TurnTo(fwd, heading), y);
            input.StopInput.ServerValue = stop;
            input.SprintInput.ServerValue = sprint && y > 0f && !stop;
        }

        /// <summary>
        /// Behind or beside the net with the target in front: skating straight there pins the goalie against the frame
        /// or the post (it has no sidestep to slide off). Swap the target for the furthest point on the way round it can
        /// already skate to in a straight line: the target, else the front corner on its side, else the back corner.
        /// The side sticks until the way is open. Measured: the body stops against the frame ~1.8 m behind the goal
        /// line and ~1.5 m out from the centre, and stalls on a post it passes within ~0.5 m of.
        /// </summary>
        bool Detour(Vector3 me, ref Vector3 target)
        {
            Vector3 inward = -Net.Out, mouth = Pack.Flat(Net.Mouth);
            float ma = Vector3.Dot(me - mouth, inward), ml = Vector3.Dot(me - mouth, Net.Right);
            float ta = Vector3.Dot(target - mouth, inward), tl = Vector3.Dot(target - mouth, Net.Right);
            // in front of it, or standing in the mouth: the way out front is open
            if (ta < 0f || ma > 0.5f || (ma > -0.4f && Mathf.Abs(ml) < Net.HalfWidth - 0.1f)) { detourSide = 0; return false; }
            float hw = Net.HalfWidth + 0.5f, back = -(Net.Depth + 0.55f), front = 0.5f;   // the frame and posts, grown by the body's radius
            // a target in the mouth is reached from straight out in front of it
            if (!SegmentHitsBox(ma, ml, Mathf.Max(ta, front + 0.05f), tl, back, front, hw)) { detourSide = 0; return false; }
            const float Wide = 0.4f, Clear = 0.8f;   // corners: out past the box by this much
            if (detourSide == 0)
            {
                if (Mathf.Abs(ml) > hw - 0.1f) detourSide = ml > 0f ? 1 : -1;
                else
                {   // behind it: the shorter way round
                    float Way(int sd)
                    {
                        Vector2 m = new Vector2(ma, ml), b = new Vector2(back - 0.6f, sd * (hw + Wide)), f = new Vector2(Clear, sd * (hw + Wide)), t = new Vector2(ta, tl);
                        return (b - m).magnitude + (f - b).magnitude + (t - f).magnitude;
                    }
                    detourSide = Way(1) <= Way(-1) ? 1 : -1;
                }
            }
            float sideL = detourSide * (hw + Wide);
            float wa = SegmentHitsBox(ma, ml, Clear, sideL, back, front, hw - 0.1f) ? back - 0.6f : Clear;
            target = mouth + inward * wa + Net.Right * sideL;
            return true;
        }

        /// <summary>Does the segment (a0,l0)-(a1,l1) in the net's frame cross the box along [aMin, aMax], lateral +-halfL?</summary>
        static bool SegmentHitsBox(float a0, float l0, float a1, float l1, float aMin, float aMax, float halfL)
        {
            float t0 = 0f, t1 = 1f;
            bool Slab(float p, float d, float lo, float hi)
            {
                if (Mathf.Abs(d) < 1e-5f) return p >= lo && p <= hi;
                float u = (lo - p) / d, w = (hi - p) / d;
                if (u > w) { float x = u; u = w; w = x; }
                t0 = Mathf.Max(t0, u); t1 = Mathf.Min(t1, w);
                return t0 <= t1;
            }
            return Slab(a0, a1 - a0, aMin, aMax) && Slab(l0, l1 - l0, -halfL, halfL);
        }

        /// <summary>
        /// Turn input that brings the facing `fwd` round to the flat direction `to` and stops there. The game's turn keys
        /// are on/off (MoveInput.x past 0.05): held, the spin builds at 1.625 rad/s^2 up to 1.375 rad/s; held against the
        /// spin, it brakes at 3.25; let go, it only drags off (3/s), coasting ~26 deg from full speed. All x TurnMultiplier
        /// (2 sliding). So brake on the opposite key once the brake only just stops it at the target.
        /// </summary>
        float TurnTo(Vector3 fwd, Vector3 to)
        {
            to.y = 0f;
            if (to.sqrMagnitude < 0.01f) return 0f;
            float a = Vector3.SignedAngle(fwd, to, Vector3.up) * Mathf.Deg2Rad, w = spin;
            if (a * w > 0f && Mathf.Abs(w) > 0.15f)   // turning its way already
                return Mathf.Abs(a) <= w * w / (2f * 3.25f * turnMult) + 0.02f ? -Mathf.Sign(w) : Mathf.Sign(a);
            if (Mathf.Abs(a) < 0.035f) return Mathf.Abs(w) > 0.3f ? -Mathf.Sign(w) : 0f;   // there (2 deg): kill what spin is left
            return Mathf.Sign(a);
        }

        /// <summary>The history has to hold Reaction seconds at this tick rate.</summary>
        void EnsureBuf(float dt)
        {
            int need = Mathf.CeilToInt(Skill.Reaction / dt) + 2;
            if (need <= Buf) return;
            Vector3 lp = seenPos[head], lv = seenVel[head];   // only on a new tick rate or level: start the history over
            seenPos = new Vector3[need]; seenVel = new Vector3[need]; Buf = need; head = 0;
            for (int k = 0; k < need; k++) { seenPos[k] = lp; seenVel[k] = lv; }
            if (filled > 0) filled = need;
        }

        /// <summary>
        /// The opponent a pass is going to: the one nearest the puck's line ahead of it (within a stick's reach, 2 m;
        /// 0.05-1.5 s out).
        /// `at` = where the puck meets him, the spot the one-timer comes from.
        /// </summary>
        bool Receiver(Vector3 pf, Vector3 vf, out Vector3 at)
        {
            at = pf; float best = 4f, v2 = vf.sqrMagnitude;
            if (v2 < 1f) return false;
            for (int s = 0; s < nSk; s++)
            {
                if (!rivals[s]) continue;
                Vector3 d = skaters[s] - pf;
                float t = Vector3.Dot(d, vf) / v2;
                if (t < 0.05f || t > 1.5f) continue;
                Vector3 on = pf + vf * t;
                float off = (skaters[s] - on).sqrMagnitude;
                if (off < best) { best = off; at = on; }
            }
            return best < 4f;
        }

        /// <summary>
        /// Every 40 ms: which puck matters, and which one could be played. Tracked = a shot on its way to the net
        /// first (soonest), then a puck somebody has on their stick, then the nearest. Pucks lying in the net or
        /// behind it don't count. Loose = the nearest slow puck in front of the net, with the distance from it to the
        /// nearest other skater.
        /// </summary>
        void Scan(Player self, Vector3 me, Vector3 mouth, Vector3 inward, float now)
        {
            nSk = 0;
            var players = PlayerRegistry.GetPlayers();
            if (players.Count > skaters.Length) { skaters = new Vector3[players.Count]; rivals = new bool[players.Count]; }
            for (int k = 0; k < players.Count; k++)
            {
                var pl = players[k];
                if (!pl || pl == self || !pl.PlayerBody) continue;
                rivals[nSk] = pl.Team != self.Team;
                skaters[nSk++] = Pack.Flat(pl.PlayerBody.transform.position);
            }
            Puck best = null, bestLoose = null; float bestScore = 60f, keepScore = 999f, looseD = 99f; bool bestLive = false;
            var pucks = PuckRegistry.GetPucks();
            for (int k = 0; k < pucks.Count; k++)
            {
                var pk = pucks[k];
                if (!pk || !pk.Rigidbody) continue;
                Vector3 pos = pk.transform.position, rel = Pack.Flat(pos) - mouth, vel = pk.Rigidbody.linearVelocity;
                float al = Vector3.Dot(rel, inward), la = Vector3.Dot(rel, Net.Right);
                if (al < -2.5f || (al < 0.05f && Mathf.Abs(la) < Net.HalfWidth + 0.15f)) continue;   // behind the net, or in it
                float dist = rel.magnitude, toward = Vector3.Dot(vel, Net.Out), score = dist; bool live = false;
                float near = 1e6f;
                for (int s = 0; s < nSk; s++) { float dd = (skaters[s] - Pack.Flat(pos)).sqrMagnitude; if (dd < near) near = dd; }
                near = Mathf.Sqrt(near);
                if (toward > 5f && al > 0f && Mathf.Abs(la + Vector3.Dot(vel, Net.Right) * al / toward) < Net.HalfWidth + 0.6f) { score = al / toward - 40f; live = true; }
                else if (near < 2.5f && dist < 30f) { score = dist - 30f; live = true; }
                else if (Pack.Flat(vel).sqrMagnitude > 16f) live = true;
                if (pk == tracked) keepScore = score;
                if (score < bestScore) { bestScore = score; best = pk; bestLive = live; }
                if (!live && al > 0.5f && al < Skill.PlayRange + 1f && pos.y - Rink.IceY < 0.3f)
                {
                    float dme = (Pack.Flat(pos) - me).sqrMagnitude;
                    if (dme < looseD) { looseD = dme; bestLoose = pk; rivalDist = near; }
                }
            }
            if (best != tracked && (!tracked || keepScore > bestScore + 1f))
            {   // a new puck: the eyes need Reaction seconds to find it, so the "seen" history starts where it is now
                tracked = best; reading = false; head = 0; filled = 0;
                if (best) { for (int k = 0; k < Buf; k++) { seenPos[k] = best.transform.position; seenVel[k] = best.Rigidbody.linearVelocity; } filled = Buf; }
            }
            if (!tracked) filled = 0;
            // A backdoor option: an opponent near the net, well across from the puck. A pass there beats any goalie
            // standing out on the puck's angle (no sidestep, slow turns), so it plays conservative depth instead.
            // An option: an opponent open in the slot, away from the puck (he could take a pass and shoot).
            backdoor = option = false;
            if (tracked)
            {
                Vector3 tp = Pack.Flat(tracked.transform.position);
                float pLat = Vector3.Dot(tp - mouth, Net.Right);
                for (int s = 0; s < nSk && !backdoor; s++)
                {
                    if (!rivals[s]) continue;
                    Vector3 r = skaters[s] - mouth;
                    float a = Vector3.Dot(r, inward), l = Vector3.Dot(r, Net.Right), fromPuck = (skaters[s] - tp).sqrMagnitude;
                    backdoor = a > 0.5f && r.sqrMagnitude < 81f && Mathf.Abs(l - pLat) > 3f && fromPuck > 4f;
                    option |= a > 0.5f && a < 9f && Mathf.Abs(l) < 4.5f && fromPuck > 6.25f;
                }
            }
            if (now >= nextAngleRoll) { angleOff = Gauss() * Skill.AngleError; nextAngleRoll = now + 2.5f; }
            trackedLive = tracked == best ? bestLive : true;
            if (bestLoose != loose) { loose = bestLoose; looseSince = now; strikes = 0; }
            if (!loose) rivalDist = 99f;
        }

        Vector3[] skaters = new Vector3[16];
        bool[] rivals = new bool[16];
        int nSk;
        bool backdoor, option;
        Vector3 passTo;
        float passUntil;

        static NetInfo Nearest(Vector3 at)
        {
            NetInfo best = null; float bd = float.MaxValue;
            foreach (var n in Rink.Nets) { float dd = Pack.Flat(n.Mouth - at).sqrMagnitude; if (dd < bd) { bd = dd; best = n; } }
            return best;
        }

        float Gauss()
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2));
        }
    }

    /// <summary>Goalie bots fill both teams, which would end warmup into a match after 60 s (pucks despawned,
    /// skaters sent to faceoff). Only humans count: with no human on one team, warmup just extends, like vanilla.</summary>
    [HarmonyPatch(typeof(PublicGameMode<PublicGameModeConfig>), "HandleWarmupTimedOut")]
    internal static class GoalieWarmupPatch
    {
        static bool Prefix(PublicGameMode<PublicGameModeConfig> __instance)
        {
            if (Goalies.All.Count == 0) return true;
            bool blue = false, red = false;
            foreach (var p in PlayerRegistry.GetPlayers())
            {
                if (!p || p.IsBot) continue;
                blue |= p.Team == PlayerTeam.Blue; red |= p.Team == PlayerTeam.Red;
            }
            if (blue && red) return true;
            Game.The<GameManager>().Server_SetGameState(GamePhase.Warmup, __instance.Config.phaseDurationMap[GamePhase.Warmup]);
            return false;
        }
    }

    /// <summary>Puts goalie bots in the empty goalie spots (server only), and takes them out again.</summary>
    internal static class Goalies
    {
        static readonly List<Player> ours = new List<Player>();
        public static IReadOnlyList<Player> All => ours;

        public static GoalieBrain BrainOf(Player p) => p ? brains.TryGetValue(p, out var b) ? b : null : null;
        static readonly Dictionary<Player, GoalieBrain> brains = new Dictionary<Player, GoalieBrain>();

        /// <summary>The game numbers its bots from here (its own constant is private).</summary>
        const ulong FirstBotId = 100000;

        public static int Spawn(GoalieLevel level)
        {
            ours.RemoveAll(p => !p);
            foreach (var p in ours) { var b = BrainOf(p); if (b != null) { b.Level = level; b.Skill = GoalieSkill.For(level); } }
            var nextId = AccessTools.Field(typeof(BotManager), "nextBotClientId");
            var makeLook = AccessTools.Method(typeof(BotManager), "CreateRandomCustomizationState");
            var makeName = AccessTools.Method(typeof(BotManager), "GetRandomBotUsername");
            int n = 0;
            foreach (var pos in Object.FindObjectsByType<PlayerPosition>(FindObjectsSortMode.None))
            {
                if (pos.IsClaimed || pos.Role != PlayerRole.Goalie || (pos.Team != PlayerTeam.Blue && pos.Team != PlayerTeam.Red)) continue;
                ulong id = (ulong)nextId.GetValue(null);
                nextId.SetValue(null, id + 1);
                int num = (int)(id - FirstBotId + 1);
                var look = (PlayerCustomizationState)makeLook.Invoke(null, null);
                string name = (string)makeName.Invoke(null, new object[] { num });
                Player player = null;
                EventManager.Trigger(new PlayerSpawnRequested(id, new PlayerGameState { Phase = PlayerPhase.TeamSelect, Team = PlayerTeam.None, Role = PlayerRole.None },
                    look, PlayerHandedness.Left, $"BOT{id}", name, num % 100, 0, 0, 0, IsBot: true, Spawned: p => player = p));
                if (!player) continue;
                var driver = player.gameObject.AddComponent<BotInputDriver>();
                var brain = new GoalieBrain(level, (int)id);
                driver.SetBrain(brain);
                brains[player] = brain;
                player.Server_SetGameState(null, pos.Team);
                pos.Server_Claim(player);
                ours.Add(player);
                n++;
            }
            Debug.Log($"[PuckControl] Goalies: spawned {n} ({level}), {ours.Count} in net");
            return n;
        }

        /// <summary>"off", or the level of the goalies in net (the menu's AI GOALIE row shows it).</summary>
        public static string Current
        {
            get
            {
                foreach (var p in ours) { var b = p ? BrainOf(p) : null; if (b != null) return b.Level.ToString().ToLowerInvariant(); }
                return "off";
            }
        }

        /// <summary>/pc goalie and the menu's AI GOALIE row. Like the game's own /bots: this process's own player
        /// (the host) or a server admin only. Returns the line to show; bad = refused.</summary>
        public static string Command(ulong clientId, string arg, out bool bad)
        {
            bad = true;
            var nm = Unity.Netcode.NetworkManager.Singleton;
            var p = PlayerRegistry.GetPlayerByClientId(clientId);
            if (!((nm && clientId == nm.LocalClientId) || (p && p.AdminLevel >= 3))) return "Only the host or an admin can add goalies.";
            if (arg == "off" || arg == "clear") { bad = false; return $"Removed {Clear()} goalie(s)."; }
            if (!TryLevel(arg, out var lvl)) return "Usage: /pc goalie [easy|normal|hard|off]";
            int n = Spawn(lvl);
            if (ours.Count == 0) return "No empty net to put a goalie in.";
            bad = false;
            return $"Goalies: {lvl.ToString().ToLowerInvariant()} ({n} new, {ours.Count} in net).";
        }

        public static int Clear()
        {
            int n = 0;
            foreach (var p in ours)
            {
                if (!p) continue;
                BotManager.Server_DespawnBot(p);
                n++;
            }
            ours.Clear(); brains.Clear();
            return n;
        }

        /// <summary>The server stopped: its players are gone already.</summary>
        public static void Forget() { ours.Clear(); brains.Clear(); }

        public static bool TryLevel(string s, out GoalieLevel l)
        {
            switch (s)
            {
                case "easy": l = GoalieLevel.Easy; return true;
                case "normal": case "": l = GoalieLevel.Normal; return true;
                case "hard": l = GoalieLevel.Hard; return true;
            }
            l = GoalieLevel.Normal; return false;
        }
    }
}
