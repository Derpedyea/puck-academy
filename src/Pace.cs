// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections;
using System.Text;
using UnityEngine;

namespace PuckControl
{
    /// <summary>
    /// Par-time check (PUCKCONTROL_PACE=1, headless). A bot skates drills on real inputs (turn/forward/sprint,
    /// the game's own skating physics and sprint stamina, no teleporting) and the runner times it like any rep.
    /// The puck is carried for it (rides ahead of the stick), so this measures skating, not puck skill:
    /// a gold time must sit comfortably above it. Logs a table and quits.
    /// </summary>
    internal sealed class Pace : MonoBehaviour
    {
        sealed class Driver : BotBrain
        {
            public Vector3 Target; public bool Active; public bool Careful;
            public override void Tick(in BotContext context, BotInputDriver d)
            {
                var input = d.Player.PlayerInput; var body = d.Player.PlayerBody;
                if (!Active) { input.MoveInput.ServerValue = Vector2.zero; input.SprintInput.ServerValue = false; input.StopInput.ServerValue = false; return; }
                Vector3 to = Target - body.transform.position; to.y = 0f;
                float angle = Vector3.SignedAngle(body.transform.forward, to, Vector3.up);
                // steer hard; full throttle when lined up, coast in turns, brake for sharp ones; sprint on straights
                float a = Mathf.Abs(angle), speed = Pack.Flat(body.Rigidbody.linearVelocity).magnitude;
                if (Careful)   // brake for sharp turns: finishes tight drills, slower on flowing ones
                {
                    input.MoveInput.ServerValue = new Vector2(Mathf.Clamp(angle / 20f, -1f, 1f), a < 30f ? 1f : 0f);
                    input.StopInput.ServerValue = a > 60f && speed > 3f;
                    input.SprintInput.ServerValue = a < 10f && to.magnitude > 6f;
                }
                else           // aggressive: never brake, coast through turns
                {
                    input.MoveInput.ServerValue = new Vector2(Mathf.Clamp(angle / 25f, -1f, 1f), a < 50f ? 1f : 0f);
                    input.StopInput.ServerValue = false;
                    input.SprintInput.ServerValue = a < 15f;
                }
            }
        }

        readonly StringBuilder log = new StringBuilder();
        readonly System.Collections.Generic.Dictionary<string, float> best = new System.Collections.Generic.Dictionary<string, float>();
        Player bot; Driver brain; Runner run;

        void Start() { StartGate.AutoStartAfter = 2f; StartCoroutine(RunAll()); }   // scripted bot: start like the old countdown

        IEnumerator RunAll()
        {
            float deadline = Time.realtimeSinceStartup + 120f;
            while (!(ServerReadinessManager.IsOpen && Rink.Ensure()) && Time.realtimeSinceStartup < deadline) yield return new WaitForSecondsRealtime(0.5f);
            BotManager.Server_SpawnBots(1, PlayerTeam.Blue);
            for (float t = 0; t < 20f && (!bot || !bot.PlayerBody); t += 0.5f)
            {
                foreach (var p in PlayerRegistry.GetPlayers())
                    if (p.IsBot) bot = p;
                yield return new WaitForSecondsRealtime(0.5f);
            }
            if (!bot) { Done("bot didn't spawn"); yield break; }
            var driver = bot.GetComponent<BotInputDriver>() ?? bot.gameObject.AddComponent<BotInputDriver>();
            brain = new Driver();
            driver.SetBrain(brain);
            Runner.TestPlayer = bot;
            run = Runner.Instance;

            log.AppendLine("drill    technique  style       gold silver | bot time   | gold / bot");
            // PUCKCONTROL_PACE_DRILLS=snake,left limits the run, so several game instances can split the drills
            string only = System.Environment.GetEnvironmentVariable("PUCKCONTROL_PACE_DRILLS");
            bool Wanted(Drill x) => string.IsNullOrEmpty(only) || System.Array.IndexOf(only.Split(','), x.Id) >= 0;
            foreach (var d in Pack.Drills)
            {
                if (d.Id == "hands" || !Wanted(d)) continue;   // hands needs dribbles; it's a straight lane anyway
                foreach (bool careful in new[] { false, true })   // two driving styles, best clean run counts
                {
                    brain.Careful = careful;
                    yield return Skate(d, deke: false);
                    if (d.Id == "snake" || d.Id == "circuit") yield return Skate(d, deke: true);
                }
            }
            log.AppendLine("verdict: gold reachable = the bot's fastest clean technique beats the gold time");
            foreach (var d in Pack.Drills)
            {
                if (!Wanted(d)) continue;
                if (d.Id == "hands") { log.AppendLine($"  {d.Id,-8} gold {d.Gold,3:0}s  not measured (needs dribbles)"); continue; }
                bool ok = best.TryGetValue(d.Id, out float b);
                log.AppendLine($"  {d.Id,-8} gold {d.Gold,3:0}s  fastest bot {(ok ? $"{b:0.0}s" : "none"),6}  {(ok && b <= d.Gold ? "REACHABLE" : "NOT REACHABLE")}");
            }
            Done("done");
        }

        IEnumerator Skate(Drill d, bool deke)
        {
            // start every rep with a full sprint tank, like a player who waited out the countdown
            for (float t = 0; t < 12f && bot.PlayerBody.Stamina < 0.99f; t += Time.deltaTime) yield return null;
            brain.Active = false;
            run.Begin(Pack.IndexOf(d.Id), out _);
            while (run.State == RunState.Ready) yield return null;
            var body = bot.PlayerBody; var l = run.Layout;
            Vector3 right = Vector3.Cross(Vector3.up, l.Facing);
            float lateral = 0f;
            brain.Active = true;
            float started = Time.time;
            while (run.State == RunState.Running && Time.time - started < 40f)
            {
                Gate next = run.GatesPassed < l.Gates.Count ? l.Gates[run.GatesPassed] : null;
                bool snakeGate = deke && next != null && run.GatesPassed < CountSnakeGates(l);
                if (snakeGate)
                {
                    // deke: skate the cone line, move the puck around each cone with the stick (0.75 m out)
                    float coneLine = Vector3.Dot(l.Cones[0] - Rink.Center, right);
                    Vector3 onLine = body.transform.position + l.Facing * 8f;
                    onLine += right * (coneLine - Vector3.Dot(onLine - Rink.Center, right));
                    brain.Target = onLine;
                }
                else
                    brain.Target = next != null ? next.Ideal
                                 : l.FinishInNet ? run.Net.Mouth + run.Net.Out * 0.5f
                                 : body.transform.position + l.Facing * 5f;
                yield return new WaitForFixedUpdate();
                var puck = run.CurrentPuck;
                if (!puck) continue;
                Vector3 f = Pack.Flat(body.transform.forward).normalized, r = Vector3.Cross(Vector3.up, f);
                float want = 0f;
                if (snakeGate)
                {
                    float side = Mathf.Sign(Vector3.Dot(next.B - next.A, right));   // gate runs from the cone outward
                    want = side * 0.75f;
                }
                lateral = Mathf.MoveTowards(lateral, want, 3f * Time.fixedDeltaTime);   // stickhandling speed: 3 m/s sideways
                Vector3 p = body.transform.position + f * 1.3f + r * lateral; p.y = Rink.IceY + 0.05f;
                puck.Rigidbody.position = p; puck.transform.position = p;
                puck.Rigidbody.linearVelocity = Pack.Flat(body.Rigidbody.linearVelocity);
            }
            brain.Active = false;
            string outcome = run.State == RunState.Result && run.LastSuccess ? $"{run.Elapsed,6:0.0}s"
                           : (run.State == RunState.Running ? "didn't finish" : run.LastReason) + $" (gates {run.GatesPassed}/{l.Gates.Count})";
            string ratio = run.State == RunState.Result && run.LastSuccess ? $"{d.Gold / run.Elapsed:0.00}x" : "-";
            if (run.State == RunState.Result && run.LastSuccess && (!best.TryGetValue(d.Id, out float prev) || run.Elapsed < prev)) best[d.Id] = run.Elapsed;
            log.AppendLine($"{d.Id,-8} {(deke ? "deke" : "skate line"),-10} {(brain.Careful ? "careful" : "aggressive"),-10} {d.Gold,5:0} {d.Silver,6:0} | {outcome,-10} | {ratio}");
            run.Stop();
            body.Server_Teleport(new Vector3(0, body.transform.position.y, 0), Quaternion.identity);
            for (int i = 0; i < 25; i++) yield return new WaitForFixedUpdate();
        }

        /// <summary>Snake-style gates come first in the layout: one per cone (lateral gates at the cone's z).</summary>
        static int CountSnakeGates(Layout l)
        {
            int n = 0;
            foreach (var c in l.Cones)
                foreach (var g in l.Gates)
                    if (Pack.Flat(g.A - c).magnitude < 0.5f && Mathf.Abs(Vector3.Dot(g.B - g.A, l.Facing)) < 0.01f) { n++; break; }
            return n;
        }

        void Done(string why)
        {
            Debug.Log("[PuckControl][Pace]\n" + log + "[PuckControl][Pace] " + why);
            Application.Quit(0);
        }
    }
}
