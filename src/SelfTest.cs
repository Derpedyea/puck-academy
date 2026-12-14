// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace PuckControl
{
    /// <summary>
    /// Headless check (PUCKCONTROL_SELFTEST=1, game in -batchmode): once a rink is loaded, builds every drill
    /// toward every net, checks it fits on the ice, skates an ideal puck path through the judge logic,
    /// builds the markers, logs PASS/FAIL and quits.
    /// </summary>
    internal sealed class SelfTest : MonoBehaviour
    {
        float next, deadline;
        int failures;
        readonly StringBuilder log = new StringBuilder();

        void Awake() { deadline = Time.realtimeSinceStartup + 240f; StartGate.AutoStartAfter = 1.6f; Controls.Greeted = true; }

        void Update()
        {
            if (Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 1f;
            if (Time.realtimeSinceStartup > deadline) { Finish("TIMEOUT: no rink loaded"); return; }
            if (!ServerReadinessManager.IsOpen || !Rink.Ensure()) return;
            Run();
        }

        void Check(bool ok, string what) { if (!ok) { failures++; log.AppendLine("  FAIL " + what); } }

        void Run()
        {
            enabled = false;
            Line($"rink centre {Rink.Center} half {Rink.HalfX:0.00} x {Rink.HalfZ:0.00} ice {Rink.IceY:0.00} nets {Rink.Nets.Count}");
            Check(Rink.Nets.Count == 2, "expected 2 nets");

            // Crossing math: perpendicular cross, miss, parallel, touch end.
            Check(Runner.Crosses(new Vector3(0, 0, -1), new Vector3(0, 0, 1), new Vector3(-1, 0, 0), new Vector3(1, 0, 0)), "cross basic");
            Check(!Runner.Crosses(new Vector3(2, 0, -1), new Vector3(2, 0, 1), new Vector3(-1, 0, 0), new Vector3(1, 0, 0)), "cross miss");
            Check(!Runner.Crosses(new Vector3(-1, 0, 0.5f), new Vector3(1, 0, 0.5f), new Vector3(-1, 0, 0), new Vector3(1, 0, 0)), "cross parallel");
            Check(!Runner.Crosses(new Vector3(0, 0, 0.1f), new Vector3(0, 0, 0.5f), new Vector3(-1, 0, 0), new Vector3(1, 0, 0)), "cross same side");

            DribbleCases();

            var dump = new System.Text.StringBuilder("[");
            foreach (var net in Rink.Nets)
            {
                var f = new Frame(net);
                Line($"net out {net.Out}: goal line {f.Goal:0.0}m, end boards {f.End:0.0}m, side boards {f.Half:0.0}m, net {net.HalfWidth * 2:0.00}m wide, {net.Depth:0.00}m deep");
                foreach (var d in Pack.Drills)
                {
                    var l = Pack.BuildLayout(d, f);
                    int before = failures;
                    var pts = new List<Vector3> { l.Start };
                    pts.AddRange(l.Cones);
                    foreach (var g in l.Gates) { pts.Add(g.A); pts.Add(g.B); }
                    if (l.HasLane) { pts.Add(l.LaneA); pts.Add(l.LaneB); }
                    foreach (var p in pts) Check(Inside(p, 0.4f), $"{d.Id}: point {p} off the ice");
                    foreach (var c in l.Cones) Check(Pack.Flat(c - l.Start).magnitude > 1.5f, $"{d.Id}: start on a cone");
                    foreach (var g in l.Gates)
                        for (float k = 0f; k <= 1f; k += 0.05f)
                            if (Rink.OnFrame(net, Vector3.Lerp(g.A, g.B, k), 0.25f)) { Check(false, $"{d.Id}: gate pokes into the net"); break; }
                    Check(Simulate(l, net, out string why), $"{d.Id}: ideal path fails ({why})");
                    if (net == Rink.Nets[0]) dump.Append(Dump(d, l, f)).Append(',');
                    int parts = Markers.TestViz(l, net);
                    Check(parts > 0, $"{d.Id}: no markers built");
                    Line($"{(failures == before ? "ok  " : "BAD ")} {d.Id,-8} gates {l.Gates.Count,2} cones {l.Cones.Count} path {l.PathLength,5:0.0}m silver {d.Silver,3:0}s gold {d.Gold,3:0}s markers {parts}");
                }
            }
            ShotGeometry();
            CourseCases();
            string dumpPath = System.Environment.GetEnvironmentVariable("PUCKCONTROL_DUMP");
            if (!string.IsNullOrEmpty(dumpPath)) System.IO.File.WriteAllText(dumpPath, dump.ToString().TrimEnd(',') + "]");
            StartCoroutine(Integration());
        }

        // ---------- live reps with a real bot, puck and physics ----------

        IEnumerator Integration()
        {
            Line("integration: spawning a bot");
            int n = BotManager.Server_SpawnBots(1, PlayerTeam.Blue);
            Player bot = null;
            for (float t = 0; t < 20f && (bot == null || !bot.PlayerBody || !bot.Stick); t += 0.5f)
            {
                foreach (var p in PlayerRegistry.GetPlayers())
                    if (p.IsBot) bot = p;
                yield return new WaitForSecondsRealtime(0.5f);
            }
            Check(n == 1 && bot && bot.PlayerBody && bot.Stick, $"bot spawn (spawned {n}, body {(bot && bot.PlayerBody)})");
            if (!bot || !bot.PlayerBody || !bot.Stick) { Finish(failures == 0 ? "PASS" : $"FAIL ({failures})"); yield break; }
            var brain = bot.GetComponent<BotInputDriver>();
            if (brain) Destroy(brain);
            // its last inputs stay held after the brain goes (seen: W + turn, so it skated off by itself)
            bot.PlayerInput.MoveInput.ServerValue = Vector2.zero;
            bot.PlayerInput.SprintInput.ServerValue = false;
            Runner.TestPlayer = bot;
            var run = Runner.Instance;

            yield return CustomDrill(run);
            yield return GearOnIce(run, bot);
            yield return Rep(run, bot, "push", Drive.Ideal, true, null);
            yield return Rep(run, bot, "snake", Drive.Ideal, true, null);
            yield return Rep(run, bot, "push", Drive.Ideal, true, null);
            yield return Rep(run, bot, "snake", Drive.Ideal, true, null);
            yield return Rep(run, bot, "behind", Drive.Ideal, true, null);
            yield return Rep(run, bot, "eight", Drive.Ideal, true, null);
            yield return Rep(run, bot, "circuit", Drive.Ideal, true, null);
            yield return Rep(run, bot, "carry", Drive.OutOfLane, false, "Left the lane");
            yield return Rep(run, bot, "left", Drive.Abandon, false, "Lost the puck");
            yield return Rep(run, bot, "push", Drive.Fumble, true, null);   // loose for ~1 s, recovered: still clears
            yield return Rep(run, bot, "circuit", Drive.SkipGate, false, "skipped a gate");
            yield return Rep(run, bot, "hands", Drive.Ideal, false, "dribbles");
            Runner.TestStickTouching = false;
            yield return Rep(run, bot, "hands", Drive.Dribble, false, "dribbles");   // weaving puck, stick never on it
            Runner.TestStickTouching = true;
            yield return Rep(run, bot, "hands", Drive.Dribble, true, null);
            Runner.TestStickTouching = false;

            run.Stop();
            yield return GhostReplay(run);
            yield return StickContact(bot);
            yield return CourseOnIce(run);
            yield return DefendersOnIce(run, bot);
            yield return FreeSkating(bot);
            yield return PackCredit(bot);
            yield return Shooting(bot);
            Check(Store.Get("push").Clears >= 1 && Store.Get("push").Medal != Medal.None, "push record saved");
            Check(Store.Get("carry").Clears == 0, "failed carry must not count as a clear");
            Check(System.IO.File.Exists(System.IO.Path.GetFullPath("PuckControl_records.json")), "records file written");
            Runner.TestPlayer = null;
            Finish(failures == 0 ? "PASS" : $"FAIL ({failures})");
        }

        // ---------- courses ----------

        /// <summary>Codes come from strangers: what isn't a course must read as nothing. And the line a course draws has to
        /// take the puck through every gate in order, or following it fails the run.</summary>
        void CourseCases()
        {
            var c = Samples.Warmup();
            string code = c.ToCode();
            var back = Course.FromCode(code);
            Check(back != null && back.Name == c.Name && back.Tip == c.Tip && back.Key == c.Key, "course code doesn't read back the same");
            foreach (var bad in new[] { null, "", "hello", code.Substring(0, code.Length / 2), code.Substring(0, 8), code.Remove(12, 6), code + "!" })
                Check(Course.FromCode(bad) == null, $"broken course code read as a course: '{bad}'");
            foreach (var (k, x, z) in new[] { ("nosuch", 0f, 0f), ("cone", 49f, 0f), ("start", 0f, 0f) })   // unknown, outside the boards, a second start
            {
                var odd = c.Copy(); odd.Items.Add(new Item(k, x, z));
                string oddCode = odd.ToCode();
                Check(Course.FromCode(oddCode) == null, $"course with a bad '{k}' at {x}, {z} was accepted");
            }
            var pack = Samples.Pack(); pack.Shots[1].Done = true;
            var read = Course.FromCode(pack.ToCode());
            Check(read != null && read.ToCode() == pack.ToCode() && read.Shots.Count == pack.Shots.Count && read.Shots[1].Done && !read.Proven, "shot pack code doesn't read back the same");
            Check(!CourseWorkshop.Shareable(read), "unfinished pack would be listed");
            pack.Shots.ForEach(s => s.Done = true);
            Check(CourseWorkshop.Shareable(Course.FromCode(pack.ToCode())), "completed pack rejected by Workshop validation");
            var mirror = pack.Shots[1];
            mirror.Items.Add(new Item("curve", 20f, 5f, 45));
            var flipped = mirror.Mirrored();
            Check(!flipped.Done && mirror.Done && flipped.Puck.Z == -mirror.Puck.Z && flipped.Puck.R == 115 && flipped.Puck.V == mirror.Puck.V, "mirrored pass or completion wrong");
            var end = CourseRules.ToWorld(mirror.Items.Last(), -1.5f, 1.5f);
            var otherEnd = CourseRules.ToWorld(flipped.Items.Last(), -1.5f, 1.5f);
            Check((otherEnd - new Vector2(end.x, -end.y)).magnitude < 0.001f, "mirrored curve corner wrong");
            // what a defender does goes along, and only a defender does something
            var men = c.Copy(); men.Items.Add(new Item("man", 0f, 0f) { Ai = Minds.Chase });
            Check(Course.FromCode(men.ToCode())?.Items.Last().Ai == Minds.Chase, "a defender forgets what to do");
            foreach (var (k, ai) in new[] { ("man", Minds.Names.Length), ("man", -1), ("cone", 1) })
            {
                men.Items[men.Items.Count - 1] = new Item(k, 0f, 0f) { Ai = ai };
                Check(Course.FromCode(men.ToCode()) == null, $"course with a '{k}' doing {ai} was accepted");
            }
            var tuned = c.Copy();
            foreach (var k in new[] { "deke", "tire", "rebound" }) tuned.Items.Add(new Item(k, 1, 2, 45));
            tuned.Items.Add(new Item("wall", 0, 0) { Length = CourseRules.MaxWall });
            tuned.Items.Add(new Item("man", 3, 0) { Ai = Minds.Patrol, Pace = Minds.MinSpeed, Range = Minds.MaxRange });
            var custom = Course.FromCode(tuned.ToCode());
            Check(custom != null && custom.Key == tuned.Key && custom.Items.Last().Pace == Minds.MinSpeed &&
                custom.Items.Last().Range == Minds.MaxRange && custom.Items[custom.Count - 2].Width == CourseRules.MaxWall, "tuned pieces lost in share code");
            foreach (var bad in new[] { new Item("deke", 0, 0) { Length = 2 }, new Item("curve", 0, 0) { Length = 2 }, new Item("wall", 0, 0) { Length = 10 },
                new Item("wall", 0, 20) { Length = 9 }, new Item("man", 0, 0) { Ai = Minds.Chase, Pace = 11, Range = 3 },
                new Item("man", 0, 0) { Ai = Minds.Block, Pace = 2, Range = 21 } })
            {
                tuned.Items[tuned.Count - 1] = bad;
                Check(Course.FromCode(tuned.ToCode()) == null, "invalid piece settings accepted for " + bad.K);
            }
            var other = c.Copy();
            foreach (var i in other.Items) if (i.K == "loopr") i.K = "loopl";
            var f = CourseRules.MakeFrame();
            foreach (var t in new[] { c, other })
            {
                var l = t.ToLayout(f);
                int passed = 0;
                Vector3? prev = null;
                foreach (var q in CourseRules.Route(t.Items).Points)
                {
                    Vector3 p = f.P(q.z, q.x) + Vector3.up * q.y;
                    if (prev is Vector3 a && passed < l.Gates.Count && Runner.Crosses(a, p, l.Gates[passed].A, l.Gates[passed].B)) passed++;
                    prev = p;
                }
                Check(passed == l.Gates.Count, $"course line only crosses {passed}/{l.Gates.Count} gates in order");
                Line($"course {t.Name}: {t.Items.Count} pieces, code {t.ToCode().Length} bytes, line crosses {passed}/{l.Gates.Count} gates");
            }
        }

        /// <summary>A course goes up when it's started and is gone again once the player moves on to a drill.</summary>
        IEnumerator CourseOnIce(Runner run)
        {
            var warmup = Samples.Warmup();
            warmup.Items.Add(new Item("wall", 0f, 0f) { Length = 7.25f });
            if (!run.BeginCourse(warmup, out var err)) { Check(false, "course didn't start: " + err); yield break; }
            int Solids() => FindObjectsByType<Collider>().Count(x => x.transform.root.name.StartsWith("PuckControl_Course"));
            yield return WaitState(() => run.State, RunState.Running, 5f);
            int up = Solids();
            Check(FindObjectsByType<BoxCollider>().Any(b => b.name == "wall" && b.transform.root.name.StartsWith("PuckControl_Course") &&
                Mathf.Abs(b.size.x - 7.25f) < 0.001f), "custom wall length missing from the ice collider");
            Check(run.State == RunState.Running && CourseHost.Now != null && up > 0, $"course not running on its pieces ({run.State}, {up} colliders)");
            run.Begin(0, out _);
            yield return new WaitForSecondsRealtime(0.5f);
            Check(CourseHost.Now == null && Solids() == 0, $"course still on the ice after starting a drill ({Solids()} colliders)");
            run.Stop();
        }

        /// <summary>Only the last rep of the last stage may award a clear.</summary>
        IEnumerator CustomDrill(Runner run)
        {
            var c = Course.NewDrill("Two ends");
            var s = c.Stage;
            s.Time = 4; s.Reps = 2; s.ConeLimit = 0; s.Cue = "Receive and skate";
            s.Items.AddRange(new[] { new Item("start", 0, 0), new Item("puck", 1, -8, 90, 10),
                new Item("cone", 2, 2), new Item("finish", 4, 0) });
            var other = PackShot.Stage();
            other.Items.AddRange(new[] { new Item("start", -18, 0, 180), new Item("goal", -CourseRules.GoalX, 0, 180) });
            c.Shots.Add(other);
            var read = Course.FromCode(c.ToCode());
            Check(read?.IsDrill == true && read.ToCode() == c.ToCode() && !read.Proven, "drill did not round trip");
            var marathon = c.Copy();
            marathon.Finished(Course.MaxStages * PackShot.MaxReps * PackShot.MaxStageTime);
            Check(Course.FromCode(marathon.ToCode())?.Proven == true && marathon.Silver > marathon.Gold, "long drill lost after setting medal times");
            var draft = c.Copy();
            draft.Shots[1].Items.Clear();
            Check(draft.Why != null && !run.BeginCourse(draft, out _), "unfinished stage started");
            draft = c.Copy();
            draft.Stage.Cue = "New cue";
            Check(draft.Key == c.Key && s.Cue != draft.Stage.Cue, "cue reset scores or copied by reference");
            draft.Stage.Dribbles = PackShot.MaxDribbles;
            Check(draft.Key != c.Key && Course.FromCode(draft.ToCode())?.Stage.Dribbles == PackShot.MaxDribbles, "dribble limit lost");
            draft.Stage.Dribbles++;
            Check(Course.FromCode(draft.ToCode()) == null, "too many dribbles accepted");
            foreach (var reps in new[] { 0, PackShot.MaxReps + 1 })
            {
                draft = c.Copy(); draft.Stage.Reps = reps;
                Check(Course.FromCode(draft.ToCode()) == null, "bad rep count accepted");
            }
            var loop = Samples.Hands(); loop.Items.Add(new Item("loopl", 1, 2, 45));
            Check(loop.Mirrored().Items.Last().K == "loopr" && loop.Mirrored().Mirrored().Items.Last().R == 45, "mirrored loop goes the wrong way");
            if (read == null || !run.BeginCourse(read, out _)) { Check(false, "drill did not start"); yield break; }
            var f = CourseRules.MakeFrame();
            void Put(float x, float z)
            {
                var b = run.CurrentPuck.Rigidbody;
                b.position = b.transform.position = f.P(z, x) + Vector3.up * 0.05f;
                b.linearVelocity = Vector3.zero;
            }
            yield return WaitState(() => run.State, RunState.Running, 5f);
            Check(Vector3.Dot(run.CurrentPuck.Rigidbody.linearVelocity, f.R) > 8, "drill feed missing");
            Put(5, 0); yield return null; yield return null;
            Check(run.State == RunState.Running, "feed cleared a line without the skater");
            Runner.TestStickTouching = true;
            Put(2, 2); yield return WaitState(() => run.State, RunState.Result, 1f);
            Check(!run.LastSuccess && run.LastReason.Contains("cones"), "cone allowance not enforced");
            float total = 0;
            for (int n = 0; n < 3; n++)
            {
                run.Retry();
                yield return WaitState(() => run.State, RunState.Running, 5f);
                Check(run.Rep == n % 2 && read.StageIndex == n / 2 && View.Drills.Drill?.Course?.StageIndex == n / 2, "wrong stage or repetition " + n);
                Put(n == 2 ? -CourseRules.GoalX - 0.3f : 5, 0);
                yield return WaitState(() => run.State, RunState.Result, 1f);
                Check(run.State == RunState.Result && run.LastSuccess, $"drill rep {n + 1} failed: {run.LastReason}");
                if (n < 2) total += run.Elapsed;
            }
            Check(run.Elapsed > total && Store.Get(c.Key).Clears == 1, "expected one timed result for three clears");
            run.Stop();
            Runner.TestStickTouching = false;
            Line($"custom drill: {read.Shots.Count} stages, 3 reps, {Store.Get(c.Key).Clears} clear");

            var give = Course.NewDrill("Exchange");
            give.Stage.Time = 2;
            give.Items.AddRange(new[] { new Item("start", 0, 0), new Item("mate", 8, 0, 180, 10), new Item("finish", 3, 0) });
            var exchange = Course.FromCode(give.ToCode());
            if (exchange == null || !run.BeginCourse(exchange, out _)) { Check(false, "give and go didn't start"); yield break; }
            yield return WaitState(() => run.State, RunState.Running, 5f);
            Runner.TestStickTouching = true;
            Put(4, 0); yield return null; yield return null;
            Runner.TestStickTouching = false;
            Put(6.6f, 0); yield return null; yield return null;
            Check(run.Receiving && Vector3.Dot(run.CurrentPuck.Rigidbody.linearVelocity, f.F) < -8, "missing scripted return pass");
            Put(2, 0); yield return null; yield return null;
            Check(run.GatesPassed == 0 && run.State == RunState.Running, "return pass cleared itself");
            Runner.TestStickTouching = true;
            yield return null; yield return null;
            Check(!run.Receiving && run.GatesPassed == 1, "receiving the return must advance to the line");
            Put(4, 0); yield return WaitState(() => run.State, RunState.Result, 1f);
            Check(run.LastSuccess && run.State == RunState.Result, "give and go did not clear");
            Runner.TestStickTouching = false;
            run.Retry();
            yield return WaitState(() => run.State, RunState.Result, 6f);
            Check(run.State == RunState.Result && !run.LastSuccess && run.LastReason.Contains("Time"), "stage clock didn't expire on retry");
            run.Stop();

            var goal = Course.NewDrill("Hands before goal");
            goal.Stage.Dribbles = 3;
            goal.Items.AddRange(Course.CopyItems(other.Items));
            if (!run.BeginCourse(goal, out _)) { Check(false, "goal stage didn't start"); yield break; }
            yield return WaitState(() => run.State, RunState.Running, 5f);
            Runner.TestStickTouching = true;
            Put(-CourseRules.GoalX - 0.3f, 0); yield return WaitState(() => run.State, RunState.Result, 1f);
            Check(!run.LastSuccess && run.LastReason.Contains("dribbles"), "goal bypassed dribbles");
            Runner.TestStickTouching = false;
            run.Stop();
        }

        IEnumerator GearOnIce(Runner run, Player bot)
        {
            var c = new Course { Name = "Gear" };
            c.Items.AddRange(new[] { new Item("start", -15, 0), new Item("finish", 26, 0),
                new Item("tire", 0, -4), new Item("deke", 0, 0), new Item("rebound", 0, 4) });
            if (!run.BeginCourse(c, out var err)) { Check(false, "gear course didn't start: " + err); yield break; }
            yield return WaitState(() => run.State, RunState.Running, 5f);
            var f = CourseRules.MakeFrame();
            foreach (var (z, side, name) in new[] { (0f, 1, "under bar"), (1.03f, 1, "bar foot"), (-4f, 1, "tire"),
                (4f, 1, "front pad"), (4f, -1, "back pad") })
            {
                if (!run.CurrentPuck) { Check(false, "lost puck testing " + name); break; }
                var b = run.CurrentPuck.Rigidbody;
                var to = f.P(z + 3f, -2f * side); to.y = bot.PlayerBody.transform.position.y;
                bot.PlayerBody.Server_Teleport(to, Quaternion.LookRotation(f.F));
                b.position = b.transform.position = f.P(z, -2f * side) + Vector3.up * 0.05f;
                b.rotation = Quaternion.identity; b.angularVelocity = Vector3.zero; b.linearVelocity = f.F * (10f * side);
                for (float t = 0; t < 0.36f; t += Time.fixedDeltaTime) yield return new WaitForFixedUpdate();
                float x = Vector3.Dot(b.position - f.O, f.F) * side, v = Vector3.Dot(b.linearVelocity, f.F) * side;
                string result = $"{name} x={x:F2} m, v={v:F2} m/s";
                log.AppendLine(result);
                Check(z == 0 ? x > 1f : z == 4 ? x < -0.5f && v < -4f : x < 0f, result);
            }
            run.Stop();
        }

        IEnumerator DefendersOnIce(Runner run, Player bot)
        {
            var c = new Course { Name = "Defenders" };
            c.Items.AddRange(new[] { new Item("start", -35f, 0f), new Item("finish", 35f, 0f),
                new Item("man", -5f, 12f) { Ai = Minds.Patrol }, new Item("man", 30f, 0f) { Ai = Minds.Block }, new Item("man", 5f, -12f) { Ai = Minds.Chase }, new Item("wall", 3.5f, -9f, 90), new Item("wall", 6.5f, -9f, 90),
                new Item("man", -17f, -12f) { Ai = Minds.Patrol, Pace = 2f, Range = 2f } });
            if (!run.BeginCourse(c, out var err)) { Check(false, "defender course didn't start: " + err); yield break; }
            yield return WaitState(() => run.State, RunState.Running, 5f);
            var f = CourseRules.MakeFrame();
            var men = FindObjectsByType<Rigidbody>().Where(b => b.name == "man" && b.transform.root.name.StartsWith("PuckControl_Course")).OrderBy(b => b.transform.GetSiblingIndex()).Select(b => b.transform).ToList();
            Vector2 At(Transform t) => new Vector2(Vector3.Dot(t.position - f.O, f.F), Vector3.Dot(t.position - f.O, f.R));
            // the run fails when the puck is left behind, so the skater stays near it, behind it and off its line
            void Follow()
            {
                var p = run.CurrentPuck ? run.CurrentPuck.transform : null; var body = bot.PlayerBody;
                if (!p || Pack.Flat(p.position - body.transform.position).magnitude < 5.5f) return;
                Vector2 q = At(p);
                var to = f.P(q.y - (q.y < 0f ? -3.5f : 3.5f), q.x - 3f); to.y = body.transform.position.y;
                body.Server_Teleport(to, body.transform.rotation);
            }
            void Puck(float x, float z, Vector2 v)
            {
                var b = run.CurrentPuck.Rigidbody;
                b.position = b.transform.position = f.P(z, x) + Vector3.up * 0.05f; b.linearVelocity = f.F * v.x + f.R * v.y; b.angularVelocity = Vector3.zero;
                Follow();
            }
            Check(men.Count == 4, $"{men.Count}/4 defenders move");
            if (men.Count != 4) { run.Stop(); yield break; }

            // side to side
            float lo = 99f, hi = -99f;
            float extent = 0f, peak = 0f;
            for (float t = 0f; t < 7f && run.State == RunState.Running; t += Time.fixedDeltaTime)
            {
                lo = Mathf.Min(lo, At(men[0]).y); hi = Mathf.Max(hi, At(men[0]).y);
                float z = At(men[3]).y;
                extent = Mathf.Max(extent, Mathf.Abs(z + 12f));
                yield return new WaitForFixedUpdate();
                peak = Mathf.Max(peak, Mathf.Abs(At(men[3]).y - z) / Time.fixedDeltaTime);
            }
            Line($"tuned patrol: {extent:0.00} m each side, peak {peak:0.00} m/s");
            Check(extent > 1.8f && extent <= 2.01f && peak > 1.7f && peak <= 2.01f, "custom defender speed or reach ignored");
            Check(lo < 9.6f && lo > 8.8f && hi > 14.4f && hi < 15.2f, $"side to side: {lo:0.0} to {hi:0.0}, not 9 to 15");

            // a hard shot at him on the move: off him, never through
            int hit = 0, through = 0;
            for (int n = 0; n < 12 && run.State == RunState.Running; n++)
            {
                Vector2 from = At(men[0]); yield return new WaitForFixedUpdate(); Vector2 step = At(men[0]) - from;
                Vector2 man = At(men[0]) + step * (7f / 40f / Time.fixedDeltaTime);
                Puck(man.x - 7f, man.y, new Vector2(40f, 0f));
                bool back = false, past = false; float last = -7f;
                for (int k = 0; k < 30; k++)
                {
                    yield return new WaitForFixedUpdate();
                    var v = run.CurrentPuck.Rigidbody.position - men[0].position; v.y = 0f;
                    float ahead = Vector3.Dot(v, f.F);
                    if (last < 0f && ahead >= 0f && Mathf.Abs(Vector3.Dot(v, f.R)) < 0.3f) past = true;
                    last = ahead;
                    if (Vector3.Dot(run.CurrentPuck.Rigidbody.linearVelocity, f.F) < 30f) back = true;
                    Follow();
                }
                if (back) hit++;
                if (!back || past) through++;
            }
            Check(hit >= 10 && through == 0, $"40 m/s pucks at a moving defender: {hit}/12 stopped, {through} went through");
            Line($"defender on the move: {hit}/12 shots at 40 m/s stopped, {through} through; side to side {lo:0.0} to {hi:0.0}");

            // in front of the net: between it and the puck
            var net = new Vector2(CourseRules.GoalX, 0f);
            foreach (float z in new[] { -8f, 8f })
            {
                for (float t = 0f; t < 2.5f && run.State == RunState.Running; t += Time.deltaTime) { Puck(28f, z, Vector2.zero); yield return null; }
                Vector2 a = (At(men[1]) - net).normalized, b = (new Vector2(28f, z) - net).normalized;
                Check(Vector2.Angle(a, b) < 8f, $"net guard stands {Vector2.Angle(a, b):0} degrees off the line from the net to the puck");
            }

            // after the puck: round the wall, to it, and away with it
            float fast = 0f, close = 99f;
            Puck(5f, -6f, Vector2.zero);
            for (float t = 0f; t < 4f && run.State == RunState.Running; t += Time.deltaTime)
            {
                Follow();
                fast = Mathf.Max(fast, run.CurrentPuck.Rigidbody.linearVelocity.magnitude); close = Mathf.Min(close, (At(men[2]) - new Vector2(5f, -6f)).magnitude);
                yield return null;
            }
            Line($"chaser: {close:0.0} m from the puck, then it left at {fast:0.0} m/s");
            Check(fast > 4f, $"the chaser never took the puck (closest {close:0.0} m)");

            Check(run.State == RunState.Running, $"defender run ended by itself: {run.State}");
            run.BeginCourse(c, out _);
            yield return null;
            Check((At(men[2]) - new Vector2(5f, -12f)).magnitude < 0.05f && (At(men[1]) - new Vector2(30f, 0f)).magnitude < 0.05f, "defenders aren't back on their spots for a new attempt");
            run.Stop();
        }

        // ---------- shooting mode ----------

        /// <summary>Every spot, both nets, both sides, both hands: on the ice, out of the net, and an example route
        /// that ends in front of the goal line with its aim point inside the net.</summary>
        void ShotGeometry()
        {
            var grip = new StickGrip(null);
            foreach (var shot in Shots.All)
            {
                if (shot.Build == null) continue;
                int before = failures, parts = 0;
                Check(shot.Steps != null && shot.Steps.Length == 2, $"{shot.Id}: needs 2 example steps");
                foreach (var net in Rink.Nets)
                {
                    var f = new Frame(net);
                    foreach (int side in new[] { 1, -1 })
                    foreach (int hand in new[] { 1, -1 })
                    {
                        var o = shot.Build(f, side, hand);
                        string at = $"{shot.Id} side {side} hand {hand} net {net.Out}";
                        var pts = new List<Vector3> { o.Start };
                        pts.AddRange(o.Path);
                        foreach (var p in pts) Check(Inside(p, 0.3f) && !Rink.InNet(net, p), $"{at}: point {p} off the ice or in the net");
                        Check(Pack.Flat(o.Path[0] - o.Puck).magnitude < 0.01f, $"{at}: example doesn't start at the puck");
                        // Closer and the blade can't get behind the puck: it jams into the boards and the skater is pushed off.
                        float puckRoom = ToBoards(o.Puck), startRoom = ToBoards(o.Start);
                        Check(puckRoom > 0.75f && startRoom > 1.5f, $"{at}: puck {puckRoom:0.00} m / skater {startRoom:0.00} m from the boards");
                        Check(Vector3.Dot(o.ShootFrom - net.Mouth, net.Out) < -0.5f, $"{at}: example shoots from behind the goal line");
                        Vector3 aim = o.Aim; aim.y = Rink.IceY + 0.05f;
                        Check(Rink.InNet(net, aim), $"{at}: example aims outside the net");
                        if (o.IsPass)   // an untouched pass must not score by itself
                        {
                            Vector3 v = Pack.Flat(o.PuckVelocity).normalized, rel = o.Puck - net.Mouth;
                            float along = Vector3.Dot(v, net.Out);
                            float cross = along > 1e-3f ? Vector3.Dot(rel + v * (-Vector3.Dot(rel, net.Out) / along), net.Right) : float.MaxValue;
                            Check(Mathf.Abs(cross) > net.HalfWidth + 0.8f, $"{at}: untouched pass heads into the net (crosses the goal line {cross:0.0} m from centre)");
                        }
                        Check(Mathf.Abs(o.Facing.magnitude - 1f) < 0.01f && Mathf.Abs(o.Facing.y) < 0.01f, $"{at}: facing not a flat unit vector");
                        DemoPath(Demo.Build(o, f, hand, grip), o, f, hand, grip, at);
                        if (parts == 0) parts = Markers.TestViz(o, net, hand);
                    }
                }
                Check(parts > 0, $"{shot.Id}: no markers built");
                Line($"{(failures == before ? "ok  " : "BAD ")} shot {shot.Id,-9} example {shot.Build(new Frame(Rink.Nets[0]), 1, 1).Path.Count} points, markers {parts}");
            }
        }

        /// <summary>The ghost that acts the shot out stays out of the net and the boards, keeps the blade within a
        /// real stick's reach and puts the puck in the net.</summary>
        void DemoPath(GhostRun run, ShotSetup o, Frame f, int hand, StickGrip grip, string at)
        {
            var sp = new GhostSpace(f);
            float clear = 9f, far = 0f;
            Vector3 puck = default;
            for (int i = 0; i < run.S.Length; i += GhostRun.Stride)
            {
                Vector3 V(int k) => new Vector3(run.S[i + k], run.S[i + k + 1], run.S[i + k + 2]);
                Vector3 body = sp.World(V(1)); puck = sp.World(V(15));
                var turn = sp.World(new Quaternion(run.S[i + 4], run.S[i + 5], run.S[i + 6], run.S[i + 7]));
                var stick = sp.World(new Quaternion(run.S[i + 11], run.S[i + 12], run.S[i + 13], run.S[i + 14]));
                float m = 0f;
                while (m < 1f && !Rink.OnFrame(f.Net, body, m + 0.05f)) m += 0.05f;
                clear = Mathf.Min(clear, m, ToBoards(body));
                far = Mathf.Max(far, grip.FlatDistance(body, turn, sp.World(V(8)) + stick * grip.Blade, hand));
            }
            Check(clear >= 0.35f, $"{at}: the demo skater comes {clear:0.00} m from the net or boards");
            Check(far <= grip.FlatReach + 0.15f, $"{at}: the demo's blade is {far:0.00} m out, a stick reaches {grip.FlatReach:0.00} m");
            Check(Rink.InNet(f.Net, puck), $"{at}: the demo's puck doesn't end in the net");
        }

        static void Fire(Puck puck, Vector3 from, Vector3 to, float speed)
        {
            from.y = Rink.IceY + 0.05f; to.y = from.y;
            puck.Rigidbody.position = from; puck.transform.position = from;
            puck.Rigidbody.linearVelocity = Pack.Flat(to - from).normalized * speed;
            puck.Rigidbody.angularVelocity = Vector3.zero;
        }

        IEnumerator WaitShot(Shooter sh, int shotsDone, float timeout)
        {
            float t0 = Time.realtimeSinceStartup;
            while (sh.State != RunState.Idle && sh.ShotNo < shotsDone && Time.realtimeSinceStartup - t0 < timeout) yield return null;
        }

        IEnumerator WaitState(System.Func<RunState> state, RunState want, float timeout)
        {
            float t0 = Time.realtimeSinceStartup;
            while (state() != want && Time.realtimeSinceStartup - t0 < timeout) yield return null;
        }

        /// <summary>The snake clears above left a ghost: it has every gate's split, and on the next rep a copy of the
        /// skater with real renderers skates off the start spot while the bot stands still.</summary>
        IEnumerator GhostReplay(Runner run)
        {
            var g = Ghosts.Get("snake");
            Check(g != null && g.Count >= 10 && g.Time > 0f, $"snake clear saved no ghost (samples {(g != null ? g.Count : 0)})");
            if (g == null) yield break;
            run.Begin(Pack.IndexOf("snake"), out _);
            Check(g.Splits.Count == run.Layout.Gates.Count, $"ghost has {g.Splits.Count} gate splits, snake has {run.Layout.Gates.Count} gates");
            yield return WaitState(() => run.State, RunState.Running, 4f);
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 1.5f && run.State == RunState.Running) yield return null;
            var v = View.Drills.Ghost?.View;   // the ghost is client side: it lives with your records
            bool shown = v != null && v.Visible;
            float moved = shown ? Pack.Flat(v.BodyPosition - run.Layout.Start).magnitude : 0f;
            int parts = v != null ? v.BodyParts : 0;
            Check(shown && moved > 0.5f, $"ghost not replaying on the next rep (shown {shown}, {moved:0.00} m off the start after 1.5 s)");
            Check(parts > 0, "ghost skater has no renderers (player prefab changed?)");
            float fade = v != null ? v.Fade : -1f;
            Check(fade >= 0f, $"ghost never faded by distance (eye: {v?.EyeSource})");
            Line($"{(shown && moved > 0.5f && parts > 0 && fade >= 0f ? "ok  " : "BAD ")} ghost: {g.Count} samples, {g.Time:0.0}s, {g.Splits.Count} splits, replays {moved:0.0} m in 1.5 s, {parts} skater parts, fade {fade:0.00} from {v?.EyeSource}");
            run.Stop();
            yield return null; yield return null;   // the view hears about the stop on the session's next tick
            Check(v == null || !v.Visible, "ghost still showing after Stop");
            Check(System.IO.File.Exists(System.IO.Path.GetFullPath("PuckControl_ghosts.json")), "ghosts file written");
        }

        /// <summary>No countdown: a rep waits on the spot until the skater moves.</summary>
        IEnumerator StartsOnMove(Player bot, string what, System.Func<RunState> state, System.Func<Vector3> facing)
        {
            var body = bot.PlayerBody;
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 1.5f) yield return null;   // idle stick resting near the puck
            bool waited = state() == RunState.Ready;
            body.Server_Teleport(body.transform.position + facing() * 1f, body.transform.rotation);   // "skates" a metre
            yield return WaitState(state, RunState.Running, 1f);
            bool started = state() == RunState.Running;
            Check(waited, $"{what}: started by itself without the skater moving ({state()})");
            Check(started, $"{what}: didn't start when the skater moved ({state()})");
            Line($"{(waited && started ? "ok  " : "BAD ")} {what}: waits on the spot ({(waited ? "yes" : "NO")}), starts on a move ({(started ? "yes" : "NO")})");
        }

        IEnumerator PackCredit(Player bot)
        {
            var sh = Shooter.Instance;
            var c = Course.NewPack("Untouched");
            c.Items.Add(new Item("start", 24f, 5f));
            c.Items.Add(new Item("puck", 35f, 0f, 0, 15f));
            if (!sh.BeginPack(c, 0, out var err)) { Check(false, err); yield break; }
            yield return WaitState(() => sh.State, RunState.Result, 10f);
            Line($"untouched feed: {sh.LastReason}, proven={c.Proven}");
            Check(sh.State == RunState.Result && sh.LastReason == "No stick touch" && !sh.LastGoal && !c.Proven, "untouched pass into net");
            sh.Stop();
            yield return null;

            c.Shots[0] = Samples.Slot(true);
            c.Shots.Add(new PackShot());
            Check(!sh.BeginPack(c, null, out _), "unfinished pack started a scored round");
            if (!sh.BeginPack(c, 0, out err)) { Check(false, err); yield break; }
            sh.Next(out _);
            Check(sh.PackShot == 0, "landed on an incomplete draft");
            // Meet a real cross-slot pass, then drive the contacted puck into goal to check credit.
            var target = sh.Setup.Start + sh.Setup.Facing * 1.2f;
            var reach = HarmonyLib.AccessTools.Field(typeof(StickPositioner), "maximumReach");
            float length = reach == null ? 2f : (float)reach.GetValue(bot.StickPositioner);
            float began = Time.time, closest = 100f;
            bool hit = false;
            while (Time.time - began < 8f && sh.State != RunState.Result)
            {
                bot.PlayerInput.StickRaycastOriginAngleInput.ServerValue = GroundStick(bot, target, length);
                yield return new WaitForFixedUpdate();
                var puck = sh.CurrentPuck;
                if (sh.State != RunState.Running || !puck || hit) continue;
                closest = Mathf.Min(closest, Pack.Flat(puck.transform.position - target).magnitude);
                if (Runner.LastStickTouch(puck, bot.Stick) < began) continue;
                hit = true;
                Fire(puck, sh.Net.Mouth - sh.Net.Out * 4f, sh.Net.Mouth, 20f);
            }
            Line($"slot feed: nearest {closest:0.00} m, contact {hit}, goal {sh.LastGoal}");
            Check(closest < 0.6f, "cross-slot feed missed the blade spot");
            Check(hit && sh.LastGoal && c.Shots[0].Done && !c.Proven, "contacted puck did not count on its own shot");
            sh.Stop();
            yield return null;
        }

        IEnumerator Shooting(Player bot)
        {
            var sh = Shooter.Instance;
            var body = bot.PlayerBody;

            // Which side is the forehand? The stick pivots at the top hand, on the shoulder opposite the blade
            // (a right shot holds the top hand at the left shoulder), so Forehand() must be the other side.
            float stickSide = bot.StickPositioner ? Vector3.Dot(bot.StickPositioner.RaycastOriginPosition - body.transform.position, body.transform.right) : 0f;
            Line($"handedness {bot.Handedness}: stick pivot (top hand) {stickSide:+0.00;-0.00} m to the right -> forehand {Shots.Forehand(bot):+0;-0}");
            Check(Mathf.Abs(stickSide) > 0.05f && Mathf.Sign(stickSide) == -Shots.Forehand(bot), "forehand side doesn't match where the stick is held");

            // 1. Start on move, drills and shooting; H mid-shot puts you back on the spot without counting the shot.
            StartGate.AutoStartAfter = -1f;
            var run = Runner.Instance;
            run.Begin(Pack.IndexOf("push"), out _);
            yield return StartsOnMove(bot, "drill", () => run.State, () => run.Layout.Facing);
            run.Stop();
            sh.Begin(Shots.IndexOf("backhand"), out _);
            sh.ToggleExample();
            yield return null; yield return null;
            bool shown = sh.ExampleVisible;
            yield return StartsOnMove(bot, "shot", () => sh.State, () => sh.Setup.Facing);
            bool hidden = !sh.ExampleVisible;
            sh.ToggleExample(); sh.ToggleExample();   // off, then on again while running = redo this shot
            bool redo = sh.State == RunState.Ready && sh.ShotNo == 0 && sh.ExampleVisible;
            Check(shown && hidden, $"example: shown while waiting {shown}, hidden once the shot runs {hidden}");
            Check(redo, $"H mid-shot: expected back on the spot, shot not counted (state {sh.State}, shots {sh.ShotNo})");
            Line($"{(shown && hidden && redo ? "ok  " : "BAD ")} example: shown while waiting, hidden on the go, H mid-shot redoes it");
            sh.ToggleExample();
            sh.Stop();
            StartGate.AutoStartAfter = 1.6f;

            // 2. A full Mixed round, every shot fired along its own example (from its shoot spot at its aim point):
            //    proves each worked example really scores, and every spot comes up (shuffle bag).
            //    The stick follows the skater through physics, so park the skater first and fire once the stick is gone:
            //    fired on the same step, it swept the puck down the ice with it.
            const float StickClear = 0.3f;
            Vector3 parked = Vector3.zero; int firedFor = -1, parkedFor = -1; var spots = new HashSet<string>();
            Shooter.TestDrive = s =>
            {
                if (s.ShotNo == firedFor || !s.CurrentPuck) return;
                if (parkedFor != s.ShotNo) { parkedFor = s.ShotNo; body.Server_Teleport(parked, body.transform.rotation); }
                if (s.TimeLeft > s.Setup.TimeLimit - StickClear) return;
                firedFor = s.ShotNo; spots.Add(s.Spot.Id);
                Fire(s.CurrentPuck, s.Pack == null ? s.Setup.ShootFrom : s.Net.Mouth - s.Net.Out * 4f + Vector3.up * 0.05f, s.Setup.Aim, 25f);   // a firm wrist shot
            };
            if (!sh.Begin(Shots.IndexOf(Shots.MixedId), out var err)) { Check(false, "shooting Begin failed: " + err); yield break; }
            parked = Rink.Center - sh.Net.Out * 12f + Vector3.up * body.transform.position.y;
            yield return WaitShot(sh, Shots.RoundShots, 60f);
            int goals = sh.Goals; string lastWhy = sh.LastReason;
            var rec = Store.Get(sh.Shot.RecordId);
            Check(goals == Shots.RoundShots, $"mixed round: {goals}/{Shots.RoundShots} example shots scored (last: '{lastWhy}')");
            Check(spots.Count == 8, $"mixed round only showed {spots.Count}/8 spots");
            Check(rec.Clears == 1 && rec.Best == Shots.RoundShots && rec.Medal == Medal.Gold, $"mixed record not saved (clears {rec.Clears}, best {rec.Best}, {rec.Medal})");
            Check(Menu.RatePending || Store.Config.RatingAsked, "first shooting gold didn't queue the rating prompt");
            Line($"{(goals == Shots.RoundShots ? "ok  " : "BAD ")} shooting round mixed, example shots -> {goals}/{Shots.RoundShots}, spots {spots.Count}, record {rec.Medal} {rec.Best}");

            // a shot pack: its own shots in order, each scored once; its pieces are gone afterwards
            parkedFor = firedFor = -1;
            var pack = Samples.Pack();
            if (!sh.BeginPack(pack, null, out err)) { Check(false, "shot pack didn't start: " + err); yield break; }
            // The round test scripts both touch and flight. PackCredit checks real contact separately.
            Runner.TestStickTouching = true;
            yield return WaitShot(sh, pack.Shots.Count, 60f);
            Runner.TestStickTouching = false;
            rec = Store.Get(pack.Key);
            Check(sh.Goals == pack.Shots.Count && rec.Best == pack.Shots.Count && rec.Medal == Medal.Gold, $"shot pack: {sh.Goals}/{pack.Shots.Count} scored (last: '{sh.LastReason}'), record {rec.Medal} {rec.Best}");
            Line($"shot pack {pack.Name}: {sh.Goals}/{pack.Shots.Count}, record {rec.Medal} {rec.Best}");
            sh.Stop();
            yield return null; yield return null;
            Check(CourseHost.Now == null, "shot pack's pieces still on the ice after stopping");

            // 3. Shot past the post -> "Wide" straight away, not after the clock.
            parkedFor = firedFor = -1;
            yield return OneShot(sh, "turn", s =>
            {
                if (parkedFor != 0) { parkedFor = 0; body.Server_Teleport(parked, body.transform.rotation); }
                if (firedFor == 0 || s.TimeLeft > s.Setup.TimeLimit - StickClear) return;
                firedFor = 0;
                Fire(s.CurrentPuck, s.Setup.ShootFrom, s.Net.Mouth + s.Net.Right * (s.Net.HalfWidth + 2.5f), 14f);
            }, false, "Wide");

            // 4. Passes arrive: untouched, the puck has to come within reach of the skater's stick.
            foreach (var id in new[] { "pass", "cross" })
            {
                float closest = float.MaxValue;
                yield return OneShot(sh, id, s =>
                {
                    Vector3 target = s.Setup.Start + s.Setup.Facing * 1.2f;
                    closest = Mathf.Min(closest, Pack.Flat(s.CurrentPuck.transform.position - target).magnitude);
                }, false, null);
                Check(closest < 1.2f, $"{id}: pass never got within 1.2 m of the skater's stick (closest {closest:0.00} m)");
                Line($"{(closest < 1.2f ? "ok  " : "BAD ")} shooting {id,-8} pass comes within {closest:0.00} m of the blade spot");
            }
            Shooter.TestDrive = null;
            sh.Stop();
        }

        IEnumerator OneShot(Shooter sh, string id, System.Action<Shooter> drive, bool expectGoal, string expectReason)
        {
            Shooter.TestDrive = drive;
            if (!sh.Begin(Shots.IndexOf(id), out var err)) { Check(false, $"{id}: Begin failed: {err}"); yield break; }
            yield return WaitShot(sh, 1, 15f);
            bool ok = sh.ShotNo >= 1 && sh.LastGoal == expectGoal && (expectReason == null || (sh.LastReason ?? "").Contains(expectReason));
            Check(ok, $"shooting {id}: expected {(expectGoal ? "goal" : "miss")} '{expectReason}', got shots {sh.ShotNo} goal={sh.LastGoal} '{sh.LastReason}'");
            if (expectReason != null) Line($"{(ok ? "ok  " : "BAD ")} shooting {id,-8} -> {(sh.LastGoal ? "goal" : "miss")} '{sh.LastReason}'");
            Shooter.TestDrive = null;
            sh.Stop();
        }

        /// <summary>The dribble counter trusts the game's stick-contact signal; prove it fires on a real collision.</summary>
        IEnumerator StickContact(Player bot)
        {
            var body = bot.PlayerBody;
            body.Server_Teleport(new Vector3(0, body.transform.position.y, 0), Quaternion.identity);
            // Aim the stick at the ice 1.4 m in front, the way bots steer theirs: through the stick-angle input.
            float reach = 2f;
            var reachField = HarmonyLib.AccessTools.Field(typeof(StickPositioner), "maximumReach");
            if (reachField != null && bot.StickPositioner) reach = (float)reachField.GetValue(bot.StickPositioner);
            Vector3 target = new Vector3(0f, Rink.IceY, 1.4f);
            for (int i = 0; i < 75; i++)
            {
                bot.PlayerInput.StickRaycastOriginAngleInput.ServerValue = GroundStick(bot, target, reach);
                yield return new WaitForFixedUpdate();
            }
            Vector3 blade = bot.Stick.BladeHandlePosition;
            bool grounded = Mathf.Abs(blade.y - Rink.IceY) < 0.4f && Pack.Flat(blade - target).magnitude < 1.5f;
            Line($"stick contact: blade {blade} (aimed at {target}, reach {reach:0.00}) -> {(grounded ? "on the ice" : "NOT on the ice")}");
            Check(grounded, "couldn't put the bot's blade on the ice, contact test is meaningless");
            if (!grounded) yield break;

            // Up to 3 pucks. Before each one, re-plant the bot and re-aim, and only fire once the blade is confirmed
            // on the ice where we aimed (an idle bot drifts, and the undriven stick can end up anywhere).
            Vector3 from = Vector3.zero; Puck puck = null; bool touched = false;
            for (int shot = 0; shot < 3 && !touched; shot++)
            {
                if (puck) { Game.Despawn(puck); puck = null; }
                body.Server_Teleport(new Vector3(0, body.transform.position.y, 0), Quaternion.identity);
                for (int i = 0; i < 50; i++) { bot.PlayerInput.StickRaycastOriginAngleInput.ServerValue = GroundStick(bot, target, reach); yield return new WaitForFixedUpdate(); }
                blade = bot.Stick.BladeHandlePosition;
                if (Mathf.Abs(blade.y - Rink.IceY) > 0.4f || Pack.Flat(blade - target).magnitude > 1.5f) continue;
                from = new Vector3(blade.x - 0.7f, Rink.IceY + 0.05f, blade.z);   // close: ice friction stops a slow puck within ~1.4 m
                puck = Game.SpawnPuck(from);
                for (int i = 0; i < 10; i++) yield return new WaitForFixedUpdate();   // let it settle on the ice
                puck.Rigidbody.linearVelocity = new Vector3(4f, 0f, 0f);
                float fired = Time.time, seen = float.NegativeInfinity;
                for (int i = 0; i < 50 && seen < fired; i++)
                {
                    bot.PlayerInput.StickRaycastOriginAngleInput.ServerValue = GroundStick(bot, target, reach);
                    yield return new WaitForFixedUpdate();
                    seen = Runner.LastStickTouch(puck, bot.Stick);   // what the dribble counter sees
                }
                touched = seen >= fired;
            }
            if (!puck) { Check(false, "blade never stayed on the ice for a contact shot"); yield break; }
            Line($"stick contact: puck from {from} at 4 m/s -> stick contact {(touched ? "registered" : "NOT registered")}, puck now {puck.transform.position}");
            Check(touched, "stick contact never registered on a real stick-puck collision");
            Game.Despawn(puck);
        }

        /// <summary>Free skate on a real stick: G puts one puck just ahead of the blade and it stays there (a puck spawned
        /// inside the blade gets shoved off at ~1.7 m/s); B + X takes you back to the saved spot with a fresh puck.</summary>
        IEnumerator FreeSkating(Player bot)
        {
            var fs = FreeSkate.Instance;
            var body = bot.PlayerBody;
            float reach = 2f;
            var reachField = HarmonyLib.AccessTools.Field(typeof(StickPositioner), "maximumReach");
            if (reachField != null && bot.StickPositioner) reach = (float)reachField.GetValue(bot.StickPositioner);
            System.Func<Vector3> ahead = () => body.transform.position + body.transform.forward * 1.4f + Vector3.up * (Rink.IceY - body.transform.position.y);
            IEnumerator Hold(int frames)
            {
                for (int i = 0; i < frames; i++) { bot.PlayerInput.StickRaycastOriginAngleInput.ServerValue = GroundStick(bot, ahead(), reach); yield return new WaitForFixedUpdate(); }
            }

            body.Server_Teleport(new Vector3(0, body.transform.position.y, 0), Quaternion.identity);
            yield return Hold(50);
            int others = 0;   // alone on the server, free skate clears the warmup pucks: yours is the only one
            if (!fs.Begin(out var err)) { Check(false, "free skate Begin failed: " + err); yield break; }
            yield return Hold(5);   // the client view hears about it on the session's next tick
            Check(Modes.Active == Mode.FreeSkate, "free skate not the active mode");
            fs.PuckToStick();   // G again: still exactly one puck of ours
            yield return Hold(30);
            var puck = fs.CurrentPuck;
            int count = PuckRegistry.GetPucks().Count - others;
            float gap = puck ? Pack.Flat(puck.transform.position - bot.Stick.BladeHandlePosition).magnitude : -1f;
            float speed = puck ? puck.Rigidbody.linearVelocity.magnitude : -1f;
            bool atStick = puck && count == 1 && gap < 0.8f && speed < 0.5f;
            Line($"{(atStick ? "ok  " : "BAD ")} free skate puck to stick: {count} puck(s), {gap:0.00} m from the blade, moving {speed:0.00} m/s after 0.6 s");
            Check(atStick, $"puck to stick: {count} pucks, {gap:0.00} m from the blade, {speed:0.00} m/s");

            fs.SetSpot();
            Vector3 saved = fs.Spot;
            body.Server_Teleport(saved + new Vector3(5f, 0f, 3f), Quaternion.Euler(0f, 90f, 0f));
            yield return Hold(10);
            fs.Reset();
            yield return Hold(3);
            float back = Pack.Flat(body.transform.position - saved).magnitude;
            float facing = Vector3.Dot(Pack.Flat(body.transform.forward).normalized, Vector3.forward);
            for (float until = Time.time + 1f; Time.time < until;) yield return Hold(1);   // the puck comes 0.45 s after the teleport
            puck = fs.CurrentPuck;
            count = PuckRegistry.GetPucks().Count - others;
            gap = puck ? Pack.Flat(puck.transform.position - bot.Stick.BladeHandlePosition).magnitude : -1f;
            bool reset = back < 0.3f && facing > 0.95f && puck && count == 1 && gap < 1f;
            Line($"{(reset ? "ok  " : "BAD ")} free skate reset: {back:0.00} m from the saved spot, facing {facing:0.00}, {count} puck(s), {gap:0.00} m from the blade");
            Check(reset, $"free skate reset: {back:0.00} m off the spot, facing {facing:0.00}, {count} pucks, puck {gap:0.00} m from the blade");
            fs.Stop();
            yield return Hold(2);
            Check(!fs.Active && Modes.Active == null, "free skate didn't stop");
            if (puck && puck.IsSpawned) Game.Despawn(puck);
        }

        /// <summary>Stick angles that put the blade on `point` (same maths Practice+ uses for its bots).</summary>
        internal static Vector2 GroundStick(Player p, Vector3 point, float reach)
        {
            Vector3 origin = p.StickPositioner ? p.StickPositioner.RaycastOriginPosition : p.PlayerBody.transform.position + Vector3.up;
            Vector3 d = point - origin;
            float flat = new Vector2(d.x, d.z).magnitude, drop = Mathf.Max(origin.y - point.y, 0.1f);
            float pitch = Mathf.Max(Mathf.Acos(Mathf.Clamp01(flat / reach)) * Mathf.Rad2Deg, Mathf.Asin(Mathf.Clamp01(drop / reach)) * Mathf.Rad2Deg + 3f);
            float yaw = Vector3.SignedAngle(p.PlayerBody.transform.forward, new Vector3(d.x, 0f, d.z), Vector3.up);
            Vector2 min = p.PlayerInput.MinimumStickRaycastOriginAngle, max = p.PlayerInput.MaximumStickRaycastOriginAngle;
            return new Vector2(Mathf.Clamp(pitch, min.x, max.x), Mathf.Clamp(yaw, min.y, max.y));
        }

        enum Drive { Ideal, OutOfLane, Abandon, SkipGate, Dribble, Fumble }

        IEnumerator Rep(Runner run, Player bot, string id, Drive how, bool expectSuccess, string expectReason)
        {
            string label = how == Drive.Dribble ? (Runner.TestStickTouching ? "Dribble" : "Weave") : how.ToString();
            int idx = Pack.IndexOf(id);
            if (!run.Begin(idx, out var err)) { Check(false, $"{id}: Begin failed: {err}"); yield break; }
            float t0 = Time.realtimeSinceStartup;
            // Weave/Dribble: hold the stick straight out to the side, or the blade trails into the puck's path.
            Vector2 aside = new Vector2(40f, 90f * Shots.Forehand(bot));
            while (run.State == RunState.Ready && Time.realtimeSinceStartup - t0 < 5f)
            {
                if (how == Drive.Dribble) bot.PlayerInput.StickRaycastOriginAngleInput.ServerValue = aside;
                yield return null;
            }
            Check(run.State == RunState.Running, $"{id}: countdown -> running (state {run.State})");
            Puck puck = run.CurrentPuck;
            Check(puck, $"{id}: puck spawned");
            // 2 m: the bot's own ragdoll can drift ~1 m during the countdown; a broken teleport would be metres off
            Check(Pack.Flat(bot.PlayerBody.transform.position - run.Layout.Start).magnitude < 2f, $"{id}: player teleported to start");
            if (!puck) yield break;

            var l = run.Layout; var net = run.Net;
            var path = new List<Vector3> { puck.transform.position };
            if (how == Drive.OutOfLane) path.Add(path[0] + Vector3.Cross(Vector3.up, l.Facing) * 6f);
            else if (how == Drive.SkipGate) path.Add(net.Mouth + net.Out * 0.3f);
            else if (how == Drive.Ideal || how == Drive.Fumble)
            {
                foreach (var g in l.Gates) path.Add(g.Ideal);
                if (l.FinishInNet) { path.Add(net.Mouth - net.Out * 1.5f); path.Add(net.Mouth + net.Out * 0.3f); }
                else path.Add(path[path.Count - 1] + l.Facing);
            }
            if (how == Drive.Dribble)   // skater glides down the lane centre, puck rocks +-0.6 m across the body
            {
                Vector3 side = Vector3.Cross(Vector3.up, l.Facing);
                Vector3 body0 = bot.PlayerBody.transform.position, end = l.Gates[0].Mid + l.Facing;
                float total = Pack.Flat(end - body0).magnitude, py = puck.transform.position.y;
                int realContacts = 0;
                for (float done = 0f; done < total && run.State == RunState.Running;)
                {
                    if (puck.CollisionReporter.IsTouching(bot.Stick.gameObject)) realContacts++;
                    yield return new WaitForFixedUpdate();
                    done += 5f * Time.fixedDeltaTime;
                    Vector3 b = body0 + l.Facing * done;
                    bot.PlayerBody.Server_Teleport(b, Quaternion.LookRotation(l.Facing));
                    bot.PlayerInput.StickRaycastOriginAngleInput.ServerValue = aside;
                    // 2.2 m ahead: out of reach of the stick held aside, so it never actually touches it.
                    Vector3 p = b + l.Facing * 2.2f + side * (0.6f * Mathf.Sin(done * 1.6f)); p.y = py;
                    puck.Rigidbody.position = p; puck.transform.position = p; puck.Rigidbody.linearVelocity = Vector3.zero;
                }
                Line($"     ({label}: real stick contacts during the weave: {realContacts} frames, dribbles counted {run.Dribbles})");
                Check(realContacts == 0, $"{label}: the stick really touched the puck, so this rep doesn't test what it claims");
                how = Drive.Ideal; path.Clear();
            }
            Vector3 bodyOffset = bot.PlayerBody.transform.position - puck.transform.position;
            const float speed = 6f;   // m/s, a brisk beginner carry
            float y = puck.transform.position.y;
            for (int s = 1; s < path.Count && run.State == RunState.Running; s++)   // (empty after Dribble)
            {
                Vector3 a = path[s - 1], b = path[s];
                float len = Pack.Flat(b - a).magnitude, done = 0f;
                while (done < len && run.State == RunState.Running)
                {
                    yield return new WaitForFixedUpdate();
                    done = Mathf.Min(len, done + speed * Time.fixedDeltaTime);
                    Vector3 p = Vector3.Lerp(a, b, done / Mathf.Max(0.001f, len)); p.y = y;
                    puck.Rigidbody.position = p; puck.transform.position = p;
                    puck.Rigidbody.linearVelocity = Vector3.zero;
                    Vector3 to = Pack.Flat(b - a);
                    Quaternion face = to.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(to.normalized) : bot.PlayerBody.transform.rotation;
                    bool hangBack = how == Drive.Fumble && run.Elapsed > 1f && run.Elapsed < 2.2f;   // skater falls behind the puck for a moment
                    if (how != Drive.Abandon && !hangBack) bot.PlayerBody.Server_Teleport(p + face * (Quaternion.Inverse(Quaternion.LookRotation(l.Facing)) * bodyOffset), face);
                }
            }
            if (how == Drive.Abandon)   // puck stays put, skater leaves
            {
                for (float t = 0; t < 7f && run.State == RunState.Running; t += Time.fixedDeltaTime)
                {
                    yield return new WaitForFixedUpdate();
                    bot.PlayerBody.Server_Teleport(bot.PlayerBody.transform.position + l.Facing * 0.1f, Quaternion.LookRotation(l.Facing));
                }
            }
            float wait = Time.realtimeSinceStartup;
            while (run.State == RunState.Running && Time.realtimeSinceStartup - wait < 5f) yield return null;
            bool ok = run.State == RunState.Result && run.LastSuccess == expectSuccess
                      && (expectReason == null
                          || (expectReason.StartsWith("!") ? run.LastReason != expectReason.Substring(1) : (run.LastReason ?? "").Contains(expectReason)));
            Check(ok, $"{id} ({label}): expected {(expectSuccess ? "success" : "fail")}, got state {run.State} success={run.LastSuccess} '{run.LastReason}' gates {run.GatesPassed}/{l.Gates.Count}");
            Line($"{(ok ? "ok  " : "BAD ")} rep {id,-7} {label,-9} -> {(run.LastSuccess ? "success" : "fail")} '{run.LastReason}' in {run.Elapsed:0.0}s, gates {run.GatesPassed}/{l.Gates.Count}, cones hit {run.ConesHit}");
        }

        // ---------- dribble counter: synthetic motion, 50 Hz, 4 s ----------

        delegate float Motion(float t);

        static int NewCount(Motion x, System.Func<float, bool> touching)
        {
            var c = new DribbleCounter();
            for (float t = 0; t < 4f; t += 0.02f) c.Feed(x(t), touching(t) ? t : float.NegativeInfinity, t);
            return c.Count;
        }

        /// <summary>Stick on the puck within 60 ms of each sideways turnaround of x (where it actually redirects).</summary>
        static System.Func<float, bool> TouchAtTurns(Motion x) => t =>
        {
            for (float u = t - 0.06f; u <= t + 0.06f; u += 0.02f)
                if ((x(u) - x(u - 0.02f)) * (x(u + 0.02f) - x(u)) <= 0f) return true;
            return false;
        };

        void DribbleCases()
        {
            const float TwoPi = 2f * Mathf.PI;
            Motion forehand = t => 0.7f + 0.2f * Mathf.Sin(TwoPi * 1.5f * t);   // narrow dribbles out on the forehand side
            Motion wide = t => 0.6f * Mathf.Sin(TwoPi * 1f * t);                 // big forehand-backhand sweeps
            Motion yaw = t => 1.2f * Mathf.Sin(15f * Mathf.Deg2Rad * Mathf.Sin(TwoPi * 0.8f * t)); // puck slides free, skater turns
            Motion wobble = t => 0.05f * Mathf.Sin(TwoPi * 6f * t);             // puck cupped, vibrating
            Motion cupped = t => 0.5f * Mathf.Sin(TwoPi * 0.8f * t);            // stick stays on it, sweeping
            // (name, motion, touches, expected new count range)
            var cases = new (string, Motion, System.Func<float, bool>, int, int)[]
            {
                ("forehand-side narrow", forehand, TouchAtTurns(forehand), 10, 12),
                ("wide sweeps", wide, TouchAtTurns(wide), 7, 8),
                ("cupped sweep", cupped, _ => true, 6, 7),
                ("turning, puck free", yaw, _ => false, 0, 0),
                ("wobble, stick on", wobble, _ => true, 0, 0),
                ("bounces, no stick", wide, _ => false, 0, 0),
            };
            Line("dribble counter, 4 s of motion:   count  (expected)");
            foreach (var (name, x, touch, lo, hi) in cases)
            {
                int newN = NewCount(x, touch);
                bool ok = newN >= lo && newN <= hi;
                Check(ok, $"dribbles '{name}': new counter gave {newN}, expected {lo}-{hi}");
                Line($"{(ok ? "ok  " : "BAD ")} {name,-24} {newN,4}  ({lo}-{hi})");
            }
        }

        /// <summary>Puck follows the gate midpoints in 0.25 m steps; same crossing / lane / net rules as a real rep.</summary>
        static bool Simulate(Layout l, NetInfo net, out string why)
        {
            var path = new List<Vector3> { l.Start + l.Facing * 0.8f };
            foreach (var g in l.Gates) path.Add(g.Ideal);
            if (l.FinishInNet) { path.Add(net.Mouth - net.Out * 1.5f); path.Add(net.Mouth + net.Out * 0.6f); }
            else if (path.Count >= 2)
            {
                // a real puck carries on through the last gate; don't stop exactly on its line
                Vector3 last = path[path.Count - 1], dir = Pack.Flat(last - path[path.Count - 2]).normalized;
                path.Add(last + dir * 1f);
            }
            int passed = 0;
            Vector3 prev = path[0];
            for (int s = 1; s < path.Count; s++)
            {
                Vector3 a = path[s - 1], b = path[s];
                int steps = Mathf.Max(1, Mathf.CeilToInt(Pack.Flat(b - a).magnitude / 0.25f));
                for (int i = 1; i <= steps; i++)
                {
                    Vector3 p = Vector3.Lerp(a, b, i / (float)steps); p.y = Rink.IceY + 0.05f;
                    if (passed < l.Gates.Count && Runner.Crosses(prev, p, l.Gates[passed].A, l.Gates[passed].B)) passed++;
                    if (l.HasLane && Runner.OutOfLane(l, p)) { why = $"left lane at {p}"; return false; }
                    if (l.FinishInNet && Rink.InNet(net, p))
                    {
                        why = passed >= l.Gates.Count ? "" : $"scored after only {passed}/{l.Gates.Count} gates";
                        return passed >= l.Gates.Count;
                    }
                    prev = p;
                }
            }
            if (l.FinishInNet) { why = "never reached the net"; return false; }
            why = $"{passed}/{l.Gates.Count} gates";
            return passed >= l.Gates.Count;
        }

        static string V(Vector3 v) => $"[{v.x:0.###},{v.z:0.###}]".Replace(" ", "");
        static string Dump(Drill d, Layout l, Frame f)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("{\"id\":\"").Append(d.Id).Append("\",\"name\":\"").Append(d.Name).Append("\",");
            sb.Append("\"start\":").Append(V(l.Start)).Append(",\"facing\":").Append(V(l.Facing)).Append(',');
            sb.Append("\"cones\":[").Append(string.Join(",", l.Cones.ConvertAll(V))).Append("],");
            sb.Append("\"gates\":[").Append(string.Join(",", l.Gates.ConvertAll(g => "[" + V(g.A) + "," + V(g.B) + "]"))).Append("],");
            sb.Append("\"lane\":").Append(l.HasLane ? "[" + V(l.LaneA) + "," + V(l.LaneB) + "," + l.LaneHalfWidth.ToString(inv) + "]" : "null").Append(',');
            sb.Append("\"net\":").Append(l.FinishInNet ? "true" : "false").Append(",\"dribbles\":").Append(l.Dribbles);
            sb.Append(",\"silver\":").Append(d.Silver.ToString(inv)).Append(",\"gold\":").Append(d.Gold.ToString(inv));
            sb.Append(",\"rink\":[").Append(Rink.HalfX.ToString(inv)).Append(',').Append(Rink.HalfZ.ToString(inv)).Append("],\"mouth\":").Append(V(f.Net.Mouth));
            sb.Append(",\"netOut\":").Append(V(f.Net.Out)).Append(",\"netHalf\":").Append(f.Net.HalfWidth.ToString(inv)).Append('}');
            return sb.ToString();
        }

        /// <summary>Distance to the nearest boards, measured (Inside() only knows the rink's box, not its curved corners).</summary>
        static float ToBoards(Vector3 p)
        {
            int mask = 1 << LayerMask.NameToLayer("Boards");
            Vector3 o = new Vector3(p.x, Rink.IceY + 0.1f, p.z);
            float best = 50f;
            for (int i = 0; i < 16; i++)
                if (Physics.Raycast(o, Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward, out var hit, best, mask, QueryTriggerInteraction.Ignore))
                    best = hit.distance;
            return best;
        }

        static bool Inside(Vector3 p, float margin) =>
            Mathf.Abs(p.x - Rink.Center.x) < Rink.HalfX - margin && Mathf.Abs(p.z - Rink.Center.z) < Rink.HalfZ - margin;

        void Line(string s) => log.AppendLine("  " + s);

        void Finish(string verdict)
        {
            Debug.Log("[PuckControl][SelfTest]\n" + log + "[PuckControl][SelfTest] " + verdict);
            Application.Quit(failures == 0 && verdict == "PASS" ? 0 : 1);
        }
    }
}
