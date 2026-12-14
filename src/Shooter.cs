// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using UnityEngine;

namespace PuckControl
{
    /// <summary>Server side: one player's shooting round. 10 shots from an awkward spot, sides alternating. Each shot
    /// waits until you move (look around first), then you have the time limit to score. Somebody's shot pack plays the
    /// same way, its shots in order. The markers and the worked example (H) are drawn by the player's client from the
    /// session's state; see View.</summary>
    internal sealed class Shooter
    {
        /// <summary>Banner time after a shot / after the round (the client shows its banner for as long).</summary>
        public const float ShotPause = 1.1f, RoundPause = 3.2f;
        const float PuckDelay = 0.3f;

        /// <summary>Headless checks: the shooting of this process's own player (see Sessions.Mine).</summary>
        public static Shooter Instance => Sessions.Mine?.Shooting;
        /// <summary>Self-test only: called each frame while a shot runs, so the test can play it.</summary>
        internal static System.Action<Shooter> TestDrive;

        public RunState State { get; private set; }
        public int Index { get; private set; } = -1;
        public Shot Shot { get; private set; }
        /// <summary>The shot pack being played, which of its shots is up, and whether its maker is trying it out: then a
        /// shot comes back until it's scored.</summary>
        public Course Pack => Shot?.Pack;
        public int PackShot { get; private set; }
        bool trying, scored;
        public bool Repeating { get; private set; }
        public int Round => Pack != null ? Pack.Shots.Count : Shots.RoundShots;
        /// <summary>The spot this shot is from (differs from Shot in Mixed).</summary>
        public Shot Spot { get; private set; }
        public ShotSetup Setup { get; private set; }
        /// <summary>Side of the net (+-1) and forehand side (+-1) this setup was built for: the client rebuilds it from these.</summary>
        public int Side { get; private set; } = 1;
        public int Hand { get; private set; } = 1;
        public int ShotNo { get; private set; }   // shots finished this round
        public int Goals { get; private set; }
        /// <summary>This round's shots so far, true = goal (the HUD's row of squares).</summary>
        public readonly List<bool> Results = new List<bool>();
        public float TimeLeft => Setup == null ? 0f : State == RunState.Running ? Setup.TimeLimit - (Time.time - startTime) : lastLeft;
        public bool LastGoal { get; private set; }
        public string LastReason { get; private set; }
        public bool RoundOver { get; private set; }
        /// <summary>H: show the worked example on every shot until it's switched off again.</summary>
        public bool ExampleOn { get; private set; }
        /// <summary>The example shows while you wait on the spot, never once the shot runs.</summary>
        public bool ExampleVisible => ExampleOn && State == RunState.Ready;
        internal Puck CurrentPuck => puck;
        internal NetInfo Net => session.Net;

        readonly Session session;
        Player player => session.Player;
        Frame frame;
        Puck puck;
        float puckSpawnTime, startTime, resultUntil, lastLeft;
        bool puckPlaced;
        readonly StartGate gate = new StartGate();
        Vector3 prevPuck;
        readonly System.Random rng = new System.Random();
        readonly List<int> bag = new List<int>();   // Mixed: every spot once, shuffled, then refill

        public Shooter(Session s) { session = s; }

        public bool Begin(int index, out string error)
        {
            if (index < 0 || index >= Shots.All.Count) { error = "No such shot."; return false; }
            if (!Ready(out error)) return false;
            if (session.PickNet() == null) { error = "Couldn't find a net on this rink."; return false; }
            trying = scored = Repeating = false;
            Index = index; Shot = Shots.All[index];
            frame = new Frame(Net);
            ExampleOn = session.ExampleByDefault;
            BeginRound();
            return true;
        }

        /// <summary>A shot pack: its shots in order. Its maker can start at any one of them to try it out.</summary>
        public bool BeginPack(Course c, int? from, out string error)
        {
            int first = Mathf.Clamp(from ?? 0, 0, c.Shots.Count - 1);
            string why = from != null ? c.Shots[first].Why : c.Why;
            if (why != null) { error = "This pack isn't finished: " + why.ToLowerInvariant() + "."; return false; }
            if (!Ready(out error)) return false;
            var f = CourseRules.MakeFrame();
            if (f == null) { error = "Couldn't find a net on this rink."; return false; }
            if (!CourseHost.Put(c, f, session, out error, first)) return false;
            trying = from != null;
            Repeating = false;
            session.Net = CourseRules.NetOf(c, f);
            Index = -1; Shot = c.ToShot(); PackShot = first; scored = false;
            frame = f;
            ExampleOn = false;
            BeginRound();
            return true;
        }

        bool Ready(out string error)
        {
            if (!Sessions.Allowed(out error)) return false;
            if (!Rink.Ensure()) { error = "No rink loaded yet."; return false; }
            if (!player || !player.PlayerBody || !player.Stick) { error = "Pick a team and a skater position first (P)."; return false; }
            if (session.Drills.State != RunState.Idle) session.Drills.Stop();
            return true;
        }

        /// <summary>X: start the round over.</summary>
        public void Retry()
        {
            if (State == RunState.Idle) return;
            if (Repeating) BeginShot(false);
            else BeginRound();
        }

        /// <summary>The next spot; in a pack, the next shot (the one you skip is a miss).</summary>
        public bool Next(out string error)
        {
            if (Pack == null) return Begin(Index < 0 ? 0 : (Index + 1) % Shots.All.Count, out error);
            error = null;
            if (trying || Repeating) { PackShot = Pack.NextPlayable(PackShot); scored = false; BeginShot(keepSpot: false); }
            else if (State != RunState.Result) End(false, "Skipped");
            return true;
        }

        /// <summary>H: example on/off. Turning it on mid-shot puts you back on the spot (that shot doesn't count).</summary>
        public void ToggleExample()
        {
            if (State == RunState.Idle || trying) return;
            if (Pack != null)
            {
                // Practice never changes a record. Returning to a scored run starts a fresh round.
                Repeating = !Repeating;
                if (Repeating) BeginShot(false);
                else BeginRound();
                return;
            }
            ExampleOn = !ExampleOn;
            if (ExampleOn && State == RunState.Running) BeginShot(keepSpot: true);
        }

        public void Stop()
        {
            if (State == RunState.Idle) return;
            DespawnPuck();
            State = RunState.Idle;
            Index = -1; Shot = null; Setup = null; Spot = null;
        }

        void BeginRound()
        {
            ShotNo = 0; Goals = 0; RoundOver = false; bag.Clear(); Results.Clear();
            session.Emit(new Msg { t = "attempt", id = Shot.RecordId });
            BeginShot(keepSpot: false);
        }

        void BeginShot(bool keepSpot)
        {
            if (!player || !player.PlayerBody) { Stop(); return; }
            RoundOver = false;
            if (Pack != null)
            {
                if (!trying && !Repeating) PackShot = ShotNo;
                else if (scored) PackShot = Pack.NextPlayable(PackShot, unscored: true);
                scored = false;
                if (!CourseHost.Put(Pack, frame, session, out _, PackShot)) { Stop(); return; }
                CourseHost.Restart(session);
                Spot = Shot;
                Setup = Pack.ToSetup(PackShot, frame);
            }
            else
            {
                if (!keepSpot || Spot == null) Spot = Shot.Build != null ? Shot : Shots.All[NextFromBag()];
                Side = ShotNo % 2 == 0 ? 1 : -1;
                Hand = Shots.Forehand(player);
                Setup = Spot.Build(frame, Side, Hand);
            }

            Session.ClearIce(puck);
            puck = null; puckPlaced = false; gate.Reset();
            Vector3 start = Setup.Start; start.y = player.PlayerBody.transform.position.y;
            player.PlayerBody.Server_Teleport(start, Quaternion.LookRotation(Setup.Facing, Vector3.up));
            player.PlayerBody.Server_SetStamina(1f);   // every shot starts rested

            puckSpawnTime = Time.time + PuckDelay;
            State = RunState.Ready;
        }

        int NextFromBag()
        {
            if (bag.Count == 0)
            {
                for (int i = 0; i < Shots.All.Count; i++) if (Shots.All[i].Build != null) bag.Add(i);
                for (int i = bag.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (bag[i], bag[j]) = (bag[j], bag[i]); }
            }
            int k = bag[bag.Count - 1];
            bag.RemoveAt(bag.Count - 1);
            return k;
        }

        public void Tick()
        {
            if (State == RunState.Idle) return;
            if (!Sessions.Allowed(out _) || !player || !player.PlayerBody || !player.Stick) { Stop(); return; }
            switch (State)
            {
                case RunState.Ready: TickReady(); break;
                case RunState.Running: TickRunning(); break;
                case RunState.Result:
                    if (Time.time < resultUntil) break;
                    if (RoundOver) BeginRound(); else BeginShot(keepSpot: false);
                    break;
            }
        }

        void TickReady()
        {
            if (!puckPlaced && Time.time >= puckSpawnTime)
            {
                Vector3 p = Setup.IsPass ? Setup.Puck : StartGate.ClearOfBlade(Setup.Puck, player.Stick);
                p.y = Rink.IceY + 0.05f;
                puck = Session.SpawnPuck(p);
                puckPlaced = true;
                gate.Placed();
            }
            if (!puckPlaced) return;
            if (!puck) { End(false, "Puck didn't spawn"); return; }
            if (!gate.Moved(player, Setup.Start, puck)) return;
            puck.Server_Unfreeze();
            if (Setup.IsPass) puck.Rigidbody.linearVelocity = Setup.PuckVelocity;
            prevPuck = puck.transform.position;
            startTime = Time.time;
            State = RunState.Running;
        }

        void TickRunning()
        {
            if (!puck || !puck.IsSpawned) { End(false, "The puck disappeared"); return; }
            TestDrive?.Invoke(this);
            if (State != RunState.Running) return;
            Vector3 p = puck.transform.position;

            if (Rink.InNet(Net, p))
            {
                // A creator can aim a feed straight into the net. Only the shooter's own blade counts.
                // A stationary puck can start the clock with the very shot that scores.
                bool goal = Pack == null || Runner.LastStickTouch(puck, player.Stick) >= (Setup.IsPass ? startTime : puckSpawnTime);
                End(goal, goal ? "Goal" : "No stick touch");
                return;
            }

            // Crossed the goal line beside the net: a miss, no need to wait out the clock.
            Vector3 v0 = prevPuck - Net.Mouth, v1 = p - Net.Mouth;
            float d0 = Vector3.Dot(v0, Net.Out), d1 = Vector3.Dot(v1, Net.Out);
            if (d0 < 0f && d1 >= 0f && Mathf.Abs(Vector3.Dot(v1, Net.Right)) > Net.HalfWidth + 0.15f) { End(false, "Wide"); return; }

            prevPuck = p;
            if (Time.time - startTime > Setup.TimeLimit) End(false, "Out of time");
        }

        void End(bool goal, string why)
        {
            lastLeft = State == RunState.Running ? Setup.TimeLimit - (Time.time - startTime) : 0f;
            if (!goal) Debug.Log($"[PuckControl] shot {Spot?.Id} side {Side} miss '{why}' puck {(puck ? puck.transform.position.ToString() : "none")} start {Setup?.Start}");
            LastGoal = goal; LastReason = why;
            if (trying) { scored = goal; if (goal) Pack.Shots[PackShot].Done = true; }
            else if (!Repeating)
            {
                if (goal) Goals++;
                Results.Add(goal);
                ShotNo++;
            }
            State = RunState.Result;
            if (puck) puck.Server_Freeze();
            RoundOver = !trying && !Repeating && ShotNo >= Round;
            resultUntil = Time.time + (RoundOver ? RoundPause : ShotPause);
            if (Repeating)
            {
                session.Emit(new Msg { t = "banner", title = goal ? "GOAL" : "Miss", sub = goal ? "Repeat" : why, secs = ShotPause });
                return;
            }
            // the client turns the last shot of a round into the medal and the record
            session.Emit(new Msg { t = "shot", id = Shot.RecordId, ok = goal, why = why, goals = Goals, shotNo = ShotNo, spot = Pack != null ? PackShot : (int?)null });
        }

        void DespawnPuck()
        {
            Game.Despawn(puck);
            puck = null;
        }
    }
}
