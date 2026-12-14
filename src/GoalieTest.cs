// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace PuckControl
{
    /// <summary>
    /// Goalie check (PUCKCONTROL_GOALIETEST=easy|normal|hard|none, headless dedicated server). Puts goalies in
    /// both nets and fires a fixed battery of shots at one of them: straight from spots in front of the net, plus
    /// cross-ice passes shot first-time. Logs the save rate by spot and the brain's cost per tick, then quits.
    /// "none" = the same shots on an empty net: every one should go in, or the battery itself is broken.
    /// PUCKCONTROL_GOALIEPROBE=1 first measures the goalie body (how much net it covers standing / down / pad out,
    /// how far a push goes). =2 runs the puck-playing check instead of the battery (PlayCheck), =3 the behind-the-net check (EscapeCheck).
    /// PUCKCONTROL_GOALIEFILM=&lt;dir&gt; (GPU batchmode, no -nographics): films a short cut of the battery at 50 fps into
    /// &lt;dir&gt;/f00000.jpg.. plus shots.csv (frame the shot left, frame it was decided, goal or save). tools/film-goalie.sh.
    /// </summary>
    internal sealed class GoalieTest : MonoBehaviour
    {
        readonly StringBuilder log = new StringBuilder();
        string level;

        void Start()
        {
            level = System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIETEST") ?? "normal";
            film = System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIEFILM");
            EventManager.Subscribe<PuckEnterGoal>(OnGoal);   // the game's own goal trigger
            StartCoroutine(Run());
        }

        void OnDestroy() => EventManager.Unsubscribe<PuckEnterGoal>(OnGoal);

        Puck shotPuck; bool goalTrigger;
        string film; int frame; readonly StringBuilder filmCsv = new StringBuilder("shot,fired,decided,result,spot\n");
        void OnGoal(PuckEnterGoal m) { if (shotPuck && m.Puck == shotPuck) goalTrigger = true; }

        /// <summary>Pass: the puck is passed from From to the shot spot at PassSpeed and shot first-time. Deke: carried in
        /// from From straight at the net to 6 m out, then cut across to the shot spot (a breakaway).</summary>
        sealed class ShotSpec { public string Spot; public float Along, Lat, TLat, TH, Speed; public bool Pass, Deke; public float FromAlong, FromLat, PassSpeed = 14f; }

        IEnumerator Run()
        {
            float deadline = Time.realtimeSinceStartup + 120f;
            while (!(ServerReadinessManager.IsOpen && Rink.Ensure()) && Time.realtimeSinceStartup < deadline) yield return new WaitForSecondsRealtime(0.5f);
            if (Rink.Nets.Count == 0) { Done("no rink"); yield break; }
            if (int.TryParse(System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIETICK"), out var hz) && hz > 0 && Game.The<PhysicsManager>())
                Game.The<PhysicsManager>().TickRate = hz;   // the brain must play the same at any tick rate
            log.AppendLine($"physics {1f / Time.fixedDeltaTime:0} Hz");
            var net = Rink.Nets[0];
            Player goalie = null, shooter = null;
            if (level != "none")
            {
                Goalies.TryLevel(level, out var lvl);
                Goalies.Spawn(lvl);
                for (float t = 0; t < 20f && !goalie; t += 0.5f)
                {
                    foreach (var g in Goalies.All)
                    {
                        var b = Goalies.BrainOf(g);
                        if (g && g.PlayerBody && b != null && b.Net == net) goalie = g;
                    }
                    yield return new WaitForSecondsRealtime(0.5f);
                }
                if (!goalie) { Done("goalie didn't spawn or didn't pick net 0"); yield break; }
                foreach (var g in Goalies.All) if (g && g != goalie && g.PlayerBody) shooter = g;   // the other net's goalie stands in as the shooter
                log.AppendLine($"goalie {goalie.Username} role {goalie.Role} defends net at {net.Mouth}");
                if (film == null && System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIEPROBE") == "1") yield return Probe(goalie, net);
                if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIEPROBE") == "2")
                {
                    if (film != null) { System.IO.Directory.CreateDirectory(film); StartCoroutine(Film(net)); }
                    yield return PlayCheck(goalie, shooter, net);
                    if (film != null) { System.IO.File.WriteAllText(System.IO.Path.Combine(film, "shots.csv"), filmCsv.ToString()); filming = false; yield return null; yield return null; }
                    Done("puck play"); yield break;
                }
                if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIEPROBE") == "3") { yield return EscapeCheck(goalie, shooter, net); Done("escape"); yield break; }
            }

            var shots = Battery();
            int reps = int.TryParse(System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIEREPS"), out var rp) && rp > 1 ? rp : 1;   // one run is +-.06 on 60 shots
            if (reps > 1) { var all = new List<ShotSpec>(); for (int r = 0; r < reps; r++) all.AddRange(shots); shots = all; }
            if (film != null)
            {
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) { Done("film needs graphics (run without -nographics)"); yield break; }
                var cut = new List<ShotSpec>();   // fast shots from every spot, then the one-timers
                for (int n = 0; n < shots.Count; n++) if (shots[n].Speed > 20f && (shots[n].Pass ? n % 2 == 0 : n % 6 == 1)) cut.Add(shots[n]);
                shots = cut;
                System.IO.Directory.CreateDirectory(film);
                StartCoroutine(Film(net));
            }
            var bySpot = new Dictionary<string, int[]>();   // spot -> {goals, shots}
            var byKind = new SortedDictionary<string, int[]>();   // target + speed -> {goals, shots}
            int goals = 0, total = 0, touchedGoals = 0;
            Vector3 inward = -net.Out;
            foreach (var s in shots)
            {
                Game.DespawnAllPucks();
                // somebody has the puck (or is waiting for the pass): without a skater there the goalie would come out for it
                Park(shooter, s.Deke ? Pack.Flat(net.Mouth) + inward * 25f + net.Right * 8f : Pack.Flat(net.Mouth) + inward * (s.Along + 1.8f) + net.Right * s.Lat, net.Out);
                if (goalie) yield return Reset(goalie, net);
                for (int i = 0; i < 20; i++) yield return new WaitForFixedUpdate();
                bool moving = s.Pass || s.Deke;
                Vector3 from = Pack.Flat(net.Mouth) + inward * (moving ? s.FromAlong : s.Along) + net.Right * (moving ? s.FromLat : s.Lat);
                from.y = Rink.IceY + 0.05f;
                var puck = Game.SpawnPuck(from);
                bool tickTrace = System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIETRACE") == "2" && s.Pass && total < 4;
                if (tickTrace) { GoalieBrain.DbgTicks = new System.Text.StringBuilder(); }
                // the goalie gets the time a shooter takes to wind up
                for (float t = 0; t < 1.2f; t += Time.fixedDeltaTime) yield return new WaitForFixedUpdate();
                Vector3 shootFrom = Pack.Flat(net.Mouth) + inward * s.Along + net.Right * s.Lat;
                if (s.Deke) { yield return Leg(puck, Pack.Flat(net.Mouth) + inward * 6f + net.Right * s.FromLat, 7f); yield return Leg(puck, shootFrom, 6f); }
                else if (s.Pass) yield return Leg(puck, shootFrom, s.PassSpeed);
                if (!moving && Pack.Flat(puck.transform.position - from).magnitude > 0.2f) log.AppendLine($"  BATTERY BROKEN: {s.Spot} puck moved {Pack.Flat(puck.transform.position - from).magnitude:0.0} m before the shot");
                Vector3 aim = net.Mouth + net.Right * s.TLat + Vector3.up * s.TH;   // on the goal line, so wide-angle shots still go in
                shotPuck = puck; goalTrigger = false;
                int fired = frame, touchedAt = -1; float fireTime = Time.fixedTime;
                string atShot = "";
                if (goalie && System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIETRACE") == "1")
                {
                    var gb0 = Goalies.BrainOf(goalie); Vector3 g0 = Pack.Flat(goalie.PlayerBody.transform.position - net.Mouth), t0 = Pack.Flat(gb0.DbgTarget - net.Mouth);
                    atShot = $" [at the shot: lat {Vector3.Dot(g0, net.Right):+0.00;-0.00} out {Vector3.Dot(g0, inward):0.00}, target lat {Vector3.Dot(t0, net.Right):+0.00;-0.00} out {Vector3.Dot(t0, inward):0.00}, read pass {gb0.DbgReadPass}, facing {Vector3.SignedAngle(inward, Pack.Flat(goalie.PlayerBody.transform.forward), Vector3.up):0} deg]";
                    gb0.DbgReadPass = false;
                }
                Fire(puck, aim, s.Speed);
                Vector3 shotDir = Pack.Flat(puck.Rigidbody.linearVelocity).normalized;
                bool scored = false, touched = false;
                for (float t = 0; t < 2f && !scored; t += Time.fixedDeltaTime)
                {
                    yield return new WaitForFixedUpdate();
                    if (goalTrigger || (puck && Rink.InNet(net, puck.transform.position))) scored = true;
                    if (puck && Vector3.Angle(Pack.Flat(puck.Rigidbody.linearVelocity), shotDir) > 15f && !touched) { touched = true; touchedAt = frame; }
                }
                if (film != null)
                {
                    filmCsv.Append($"{total},{fired},{(scored || touchedAt < 0 ? frame : touchedAt)},{(scored ? "goal" : "save")},{s.Spot}\n");   // a save reads at the touch
                    for (float t = 0; t < 0.6f; t += Time.fixedDeltaTime) yield return new WaitForFixedUpdate();   // let the save/goal read
                }
                if (tickTrace) { log.AppendLine($"  ticks {s.Spot} aim {s.TLat:+0.00;-0.00} {(scored ? "GOAL" : "save")} fired {fireTime:0.00}"); log.Append(GoalieBrain.DbgTicks); GoalieBrain.DbgTicks = null; }
                if (atShot != "") log.AppendLine($"  trace {(scored ? "GOAL" : "save")} {s.Spot,-14} aim {s.TLat:+0.00;-0.00} h {s.TH:0.00}{atShot}");
                if (scored && goalie)
                {
                    var gb = Goalies.BrainOf(goalie); Vector3 gr = Pack.Flat(goalie.PlayerBody.transform.position - net.Mouth);
                    log.AppendLine($"  goal {s.Spot,-11} aim {s.TLat:+0.00;-0.00} h {s.TH:0.00} v {s.Speed:0} {(touched ? "after a touch" : "clean")} | goalie at lat {Vector3.Dot(gr, net.Right):+0.00;-0.00} out {Vector3.Dot(gr, inward):0.00}, {(gb.DbgAt >= fireTime ? $"went down {gb.DbgAt - fireTime:0.00} s after the shot: miss {gb.DbgMiss:0.00} h {gb.DbgH:0.00} t {gb.DbgT:0.00} side {gb.DbgSide} push {gb.DbgPush}" : "never went down")}; {(gb.DbgSeenAt >= fireTime ? $"saw it {gb.DbgSeenAt - fireTime:0.00} s after: miss {gb.DbgSeenMiss:0.00} off {gb.DbgSeenOff:+0.00;-0.00} t {gb.DbgSeenT:0.00} down {gb.DbgDown}" : "never saw a threat")}");
                }
                if (!scored && level == "none" && puck)
                {
                    Vector3 r = puck.transform.position - net.Mouth;
                    log.AppendLine($"  control miss {s.Spot} aim lat {s.TLat:+0.00;-0.00} h {s.TH:0.00} v {s.Speed:0}: puck ended lat {Vector3.Dot(r, net.Right):+0.00;-0.00} depth {Vector3.Dot(r, net.Out):+0.00;-0.00} y {r.y:0.00}");
                }
                total++; if (scored) goals++; if (scored && touched) touchedGoals++;
                if (!bySpot.TryGetValue(s.Spot, out var c)) bySpot[s.Spot] = c = new int[2];
                c[0] += scored ? 1 : 0; c[1]++;
                string kind = (s.TLat == 0f ? "centre low" : s.TH > 0.5f ? "corner high" : "corner low") + (s.Speed > 20f ? " fast" : " slow");
                if (!byKind.TryGetValue(kind, out var k)) byKind[kind] = k = new int[2];
                k[0] += scored ? 1 : 0; k[1]++;
            }
            Game.DespawnAllPucks();
            if (film != null) { System.IO.File.WriteAllText(System.IO.Path.Combine(film, "shots.csv"), filmCsv.ToString()); filming = false; yield return null; yield return null; }
            log.AppendLine($"level {level}: {total} shots, {goals} goals ({touchedGoals} after a touch: rebounds/deflections), save rate {(total - goals) / (float)total:0.000}");
            foreach (var kv in bySpot) log.AppendLine($"  {kv.Key,-12} {kv.Value[1] - kv.Value[0],2}/{kv.Value[1]} saved");
            foreach (var kv in byKind) log.AppendLine($"  {kv.Key,-17} {kv.Value[1] - kv.Value[0],2}/{kv.Value[1]} saved");
            if (GoalieBrain.Ticks > 0) log.AppendLine($"brain cost: {GoalieBrain.TickMs * 1000.0 / GoalieBrain.Ticks:0.0} us/tick over {GoalieBrain.Ticks} ticks (both goalies)");
            Done("done");
        }

        bool filming;

        /// <summary>A fixed camera behind the shooters, every frame to a JPG. captureFramerate pins game time to 50 fps
        /// whatever the encode costs, so the frames play back at real speed.</summary>
        IEnumerator Film(NetInfo net)
        {
            int k = int.TryParse(System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_SCALE"), out var sc) && sc > 1 ? sc : 1;   // 2 = 2560x1440 for stills
            int W = 1280 * k, H = 720 * k;
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            var cam = new GameObject("PC_GoalieFilmCam").AddComponent<Camera>();
            cam.fieldOfView = 26f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 500f; cam.targetTexture = rt; cam.enabled = false;
            Vector3 inward = -net.Out, look = net.Mouth + inward * 2f + Vector3.up * 0.5f;
            cam.transform.position = net.Mouth + inward * 15f + net.Right * 2.5f + Vector3.up * 3.6f;
            cam.transform.LookAt(look);
            Time.captureFramerate = 50;
            filming = true;
            while (filming)
            {
                yield return null;   // WaitForEndOfFrame doesn't fire in batchmode; a manual Render works anywhere
                cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0); tex.Apply(false);
                RenderTexture.active = prev;
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(film, $"f{frame:00000}.jpg"), tex.EncodeToJPG(88));
                frame++;
            }
            Time.captureFramerate = 0;
        }

        /// <summary>Send the puck flat along the ice to `to` at `speed`; returns when it gets there (or passes it).</summary>
        static IEnumerator Leg(Puck puck, Vector3 to, float speed)
        {
            Vector3 leg = Pack.Flat(to - puck.transform.position);
            puck.Rigidbody.linearVelocity = leg.normalized * speed;
            for (float t = 0; t < 3f && Pack.Flat(puck.transform.position - to).magnitude > 0.5f && Vector3.Dot(Pack.Flat(to - puck.transform.position), leg) > 0f; t += Time.fixedDeltaTime)
                yield return new WaitForFixedUpdate();
        }

        /// <summary>Velocity that carries the puck from where it is to `aim` at `speed` (flat), under gravity.</summary>
        static void Fire(Puck puck, Vector3 aim, float speed)
        {
            Vector3 p = puck.transform.position;
            Vector3 flat = Pack.Flat(aim - p);
            float t = flat.magnitude / speed;
            float vy = (aim.y - p.y - 0.5f * Physics.gravity.y * t * t) / t;
            puck.Rigidbody.linearVelocity = flat.normalized * speed + Vector3.up * vy;
            puck.Rigidbody.angularVelocity = Vector3.zero;
        }

        /// <summary>Between shots: wait for the goalie to be back in its crease, square and still (it may be out
        /// shooting a rebound away). Fallen or still not home after 4 s: put it there.</summary>
        IEnumerator Reset(Player g, NetInfo net)
        {
            var body = g.PlayerBody;
            if (!body) yield break;
            for (int i = 0; i < 400 && !body.HasFallen; i++)
            {
                if (Pack.Flat(body.transform.position - net.Mouth).magnitude < 1.7f && Vector3.Angle(Pack.Flat(body.transform.forward), -net.Out) < 20f
                    && !body.IsSliding && Pack.Flat(body.Rigidbody.linearVelocity).magnitude < 0.5f) yield break;
                yield return new WaitForFixedUpdate();
            }
            Vector3 home = net.Mouth - net.Out * 0.6f; home.y = body.transform.position.y;
            body.Server_Teleport(home, Quaternion.LookRotation(-net.Out));
            for (int i = 0; i < 80; i++) yield return new WaitForFixedUpdate();
        }

        /// <summary>6 spots x 5 targets x 2 speeds (less near-post shots from the sharp angles), then 8 cross-ice one-timers
        /// to the far post, the same 8 to the short side (a goalie that slides past the angle gets beaten there), 4 off a
        /// slow pass, and 4 breakaways with a deke. Same list every run.</summary>
        List<ShotSpec> Battery()
        {
            var l = new List<ShotSpec>();
            var spots = new (string name, float along, float lat)[]
            {
                ("slot", 8f, 0f), ("high slot", 13f, 1.5f), ("left wing", 6f, -5f), ("right wing", 6f, 5f), ("left angle", 2.2f, -4f), ("right angle", 2.2f, 4f),
            };
            float hw = Rink.Nets[0].HalfWidth - 0.45f, hh = Rink.Nets[0].Height;
            var targets = new (float lat, float h)[] { (-hw, 0.1f), (hw, 0.1f), (-hw, hh - 0.3f), (hw, hh - 0.3f), (0f, 0.08f) };
            string only = System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIESPOTS");   // "left angle,one-timer": iterate on a few
            bool Wanted(string spot) => string.IsNullOrEmpty(only) || System.Array.IndexOf(only.Split(','), spot) >= 0;
            foreach (var s in spots)
                if (Wanted(s.name))
                foreach (var t in targets)
                {
                    if (s.lat * t.lat > 0f && Mathf.Abs(s.lat - t.lat) / s.along > 1.2f) continue;   // near post past ~50 deg: the post itself stops it
                    foreach (float v in new[] { 18f, 25f })
                        l.Add(new ShotSpec { Spot = s.name, Along = s.along, Lat = s.lat, TLat = t.lat, TH = t.h, Speed = v });
                }
            for (int i = 0; i < 8 && Wanted("one-timer"); i++)
            {
                float side = i % 2 == 0 ? 1f : -1f;
                l.Add(new ShotSpec { Spot = "one-timer", Pass = true, FromAlong = 7f, FromLat = -3.5f * side, Along = 5f, Lat = 2.5f * side,
                    TLat = -side * hw, TH = i < 4 ? 0.1f : hh - 0.3f, Speed = 22f });
            }
            for (int i = 0; i < 8 && Wanted("one-timer near"); i++)
            {
                float side = i % 2 == 0 ? 1f : -1f;
                l.Add(new ShotSpec { Spot = "one-timer near", Pass = true, FromAlong = 7f, FromLat = -3.5f * side, Along = 5f, Lat = 2.5f * side,
                    TLat = side * hw, TH = i < 4 ? 0.1f : hh - 0.3f, Speed = 22f });
            }
            for (int i = 0; i < 4 && Wanted("slow pass"); i++)
            {
                float side = i % 2 == 0 ? 1f : -1f;
                l.Add(new ShotSpec { Spot = "slow pass", Pass = true, PassSpeed = 9f, FromAlong = 7f, FromLat = -3.5f * side, Along = 5f, Lat = 2.5f * side,
                    TLat = (i < 2 ? -side : side) * hw, TH = 0.1f, Speed = 22f });
            }
            for (int i = 0; i < 4 && Wanted("breakaway"); i++)
            {
                float side = i % 2 == 0 ? 1f : -1f;
                l.Add(new ShotSpec { Spot = "breakaway", Deke = true, FromAlong = 16f, FromLat = 0f, Along = 3.5f, Lat = 1.6f * side,
                    TLat = -side * hw, TH = i < 2 ? 0.1f : hh - 0.3f, Speed = 20f });
            }
            return l;
        }

        /// <summary>How much of the net the goalie body covers in each stance, and how far one push moves it.</summary>
        IEnumerator Probe(Player g, NetInfo net)
        {
            var brain = Goalies.BrainOf(g);
            brain.Manual = true;
            var input = g.PlayerInput; var body = g.PlayerBody;
            body.Server_Teleport(new Vector3(net.Mouth.x, body.transform.position.y, net.Mouth.z) - net.Out * 0.6f, Quaternion.LookRotation(-net.Out));
            void Set(bool slide, bool el, bool er)
            {
                input.MoveInput.ServerValue = Vector2.zero; input.SlideInput.ServerValue = slide;
                input.ExtendLeftInput.ServerValue = el; input.ExtendRightInput.ServerValue = er; input.StopInput.ServerValue = true;
            }
            foreach (var (name, slide, el, er) in new[] { ("standing", false, false, false), ("down", true, false, false), ("down+padL", true, true, false), ("down+padR", true, false, true) })
            {
                Set(slide, el, er);
                for (int i = 0; i < 60; i++) yield return new WaitForFixedUpdate();
                log.AppendLine($"probe {name,-10} {Cover(body)}");
            }
            // one push each way from a stand-still drop
            foreach (bool right in new[] { true, false })
            {
                Set(false, false, false);
                body.Server_Teleport(new Vector3(net.Mouth.x, body.transform.position.y, net.Mouth.z) - net.Out * 0.6f, Quaternion.LookRotation(-net.Out));
                for (int i = 0; i < 60; i++) yield return new WaitForFixedUpdate();
                Set(true, false, false);
                for (int i = 0; i < 10; i++) yield return new WaitForFixedUpdate();
                Vector3 a = body.transform.position; float t0 = Time.fixedTime;
                if (right) body.DashRight(); else body.DashLeft();
                float at015 = 0f, at03 = 0f;
                for (int i = 0; i < 150; i++)
                {
                    yield return new WaitForFixedUpdate();
                    float dt = Time.fixedTime - t0, moved = Pack.Flat(body.transform.position - a).magnitude;
                    if (at015 == 0f && dt >= 0.15f) at015 = moved;
                    if (at03 == 0f && dt >= 0.3f) at03 = moved;
                }
                float sideways = Vector3.Dot(Pack.Flat(body.transform.position - a), body.transform.right);
                log.AppendLine($"probe push {(right ? "right" : "left ")} moved {at015:0.00} m in 0.15 s, {at03:0.00} in 0.3 s, {Pack.Flat(body.transform.position - a).magnitude:0.00} in 1.5 s (sideways {sideways:+0.00;-0.00}), pad out L/R {body.IsExtendedLeft}/{body.IsExtendedRight}");
            }
            // shuffle: 1 m to the side on the brain's own controller
            Set(false, false, false);
            body.Server_Teleport(new Vector3(net.Mouth.x, body.transform.position.y, net.Mouth.z) - net.Out * 0.6f, Quaternion.LookRotation(-net.Out));
            for (int i = 0; i < 80; i++) yield return new WaitForFixedUpdate();
            brain.Manual = false;
            log.AppendLine($"probe stamina after: {body.Stamina:0.00}");
        }

        /// <summary>
        /// Puck playing (PUCKCONTROL_GOALIEPROBE=2). A puck is laid dead on the ice at a few spots in front of the net
        /// with nobody near: does the goalie go and shoot it away, how hard, which way, and how soon is it back in the
        /// crease. Then the same puck with a skater (the other goalie bot, driven by hand) coming for it: it should stay home.
        /// </summary>
        IEnumerator PlayCheck(Player g, Player other, NetInfo net)
        {
            var brain = Goalies.BrainOf(g); var body = g.PlayerBody;
            Vector3 inward = -net.Out, mouth = Pack.Flat(net.Mouth);
            var drops = new (float along, float lat, bool rival)[] { (1.5f, 0f, false), (2.5f, 1.5f, false), (3f, -2f, false), (4.5f, 0.5f, false), (6f, -1.5f, false), (4.5f, 0.5f, true) };
            int cleared = 0, plain = 0;
            foreach (var dr in drops)
            {
                Game.DespawnAllPucks();
                Vector3 home = net.Mouth + inward * 0.6f; home.y = body.transform.position.y;
                body.Server_Teleport(home, Quaternion.LookRotation(inward));
                Park(other, mouth + inward * 40f, inward);
                for (int i = 0; i < 100; i++) yield return new WaitForFixedUpdate();
                Vector3 at = mouth + inward * dr.along + net.Right * dr.lat; at.y = Rink.IceY + 0.05f;
                var puck = Game.SpawnPuck(at);
                if (dr.rival && other)
                {   // a skater 7 m up ice, sprinting at the puck
                    Park(other, Pack.Flat(at) + inward * 7f, net.Out);
                    other.PlayerInput.MoveInput.ServerValue = new Vector2(0f, 1f); other.PlayerInput.SprintInput.ServerValue = true;
                }
                var trace = new StringBuilder(); int last = -1, nTrace = 0, fired = frame, backAt = -1;
                float t0 = Time.fixedTime, tClear = -1f, peak = 0f, maxOut = 0f, tBack = -1f, minAlong = 99f; Vector3 vClear = Vector3.zero;
                for (float t = 0; t < (dr.rival ? 2.5f : 9f) && puck; t += Time.fixedDeltaTime)
                {
                    yield return new WaitForFixedUpdate();
                    if (brain.DbgPlay != last && nTrace++ < 40) { last = brain.DbgPlay; Vector3 dq = Pack.Flat(puck.transform.position - body.transform.position); trace.Append($" {Time.fixedTime - t0:0.00}:{last}(f{Vector3.Dot(dq, body.transform.forward):0.0} r{Vector3.Dot(dq, body.transform.right):+0.0;-0.0})"); }
                    float outD = Pack.Flat(body.transform.position - net.Mouth).magnitude; maxOut = Mathf.Max(maxOut, outD);
                    Vector3 v = Pack.Flat(puck.Rigidbody.linearVelocity); float sp = v.magnitude;
                    if (tClear < 0f && sp > 6f) tClear = Time.fixedTime - t0;
                    if (tClear >= 0f)
                    {
                        if (sp > peak) { peak = sp; vClear = v; }
                        minAlong = Mathf.Min(minAlong, Vector3.Dot(Pack.Flat(puck.transform.position) - mouth, inward));
                        if (tBack < 0f && outD < 1.6f) { tBack = Time.fixedTime - t0 - tClear; backAt = frame; }
                        if (Time.fixedTime - t0 - tClear > 3f) break;
                    }
                }
                if (dr.rival)
                {
                    log.AppendLine($"play along {dr.along:0.0} lat {dr.lat:+0.0;-0.0} skater closing: goalie went {maxOut:0.0} m from the net mouth (stays home = under 2)");
                    Park(other, mouth + inward * 40f, inward);
                    filmCsv.Append($"{plain},{fired},{frame - 45},{(maxOut < 2f ? "stay" : "left")},skater closing\n");
                    continue;
                }
                plain++;
                if (tClear < 0f) { log.AppendLine($"play along {dr.along:0.0} lat {dr.lat:+0.0;-0.0}: NOT cleared in 9 s, goalie went {maxOut:0.0} m out |{trace}"); continue; }
                float end = puck ? Pack.Flat(puck.transform.position - net.Mouth).magnitude : -1f;
                bool ok = Vector3.Dot(vClear, inward) > 0f && minAlong > 0.3f && end > 8f;
                if (ok) cleared++;
                filmCsv.Append($"{plain},{fired},{(backAt < 0 ? frame : backAt) - 20},{(ok ? "clear" : "left")},{dr.along:0.0} m out\n");
                log.AppendLine($"play along {dr.along:0.0} lat {dr.lat:+0.0;-0.0}: struck at {tClear:0.0} s, {peak:0.0} m/s, {Mathf.Atan2(Vector3.Dot(vClear, net.Right) * (dr.lat < 0f ? -1f : 1f), Vector3.Dot(vClear, inward)) * Mathf.Rad2Deg:+0;-0} deg off straight up ice (+ = to the puck's own side), puck {end:0.0} m from the net 3 s later (closest to the goal line {minAlong:0.0}), goalie went {maxOut:0.0} m out, back in the crease {(tBack < 0f ? "NOT within 3 s" : $"{tBack:0.0} s after")}{(ok && peak > 12f ? "" : (ok ? "" : "  <- BAD CLEAR") + " |" + trace)}");
            }
            log.AppendLine($"play: {cleared}/{plain} loose pucks cleared up ice");
            Game.DespawnAllPucks();
        }

        /// <summary>
        /// Behind the net (PUCKCONTROL_GOALIEPROBE=3). The goalie is dropped behind or beside its net, facing either
        /// way, with nothing to play or with a skater holding a puck in the slot: it should skate round the net and
        /// be back in the crease, not pinned against the frame.
        /// </summary>
        IEnumerator EscapeCheck(Player g, Player other, NetInfo net)
        {
            var body = g.PlayerBody;
            Vector3 inward = -net.Out, mouth = Pack.Flat(net.Mouth);
            var spots = new (float along, float lat)[] { (-2.2f, 0f), (-1.8f, 1.2f), (-1.0f, -1.8f), (-0.3f, 1.7f), (-0.5f, -4f), (-2f, 3f) };
            int back = 0, n = 0;
            foreach (bool slot in new[] { false, true })
            foreach (var sp in spots)
            foreach (bool faceIce in new[] { true, false })
            {
                Game.DespawnAllPucks();
                if (slot)
                {
                    Vector3 pa = mouth + inward * 7f + net.Right * 1.5f;
                    Park(other, pa + inward * 0.9f, net.Out);
                    pa.y = Rink.IceY + 0.05f; Game.SpawnPuck(pa);
                }
                else Park(other, mouth + inward * 40f, inward);
                Vector3 at = mouth + inward * sp.along + net.Right * sp.lat; at.y = body.transform.position.y;
                body.Server_Teleport(at, Quaternion.LookRotation(faceIce ? inward : net.Out));
                float tHome = -1f, stuck = 0f, maxStuck = 0f; Vector3 last = Pack.Flat(at);
                var tr = new StringBuilder(); float nextTr = 0f;
                for (float t = 0; t < 8f; t += Time.fixedDeltaTime)
                {
                    yield return new WaitForFixedUpdate();
                    Vector3 r = Pack.Flat(body.transform.position) - mouth;
                    float a = Vector3.Dot(r, inward), l = Vector3.Dot(r, net.Right);
                    if (t >= nextTr) { nextTr += 0.4f; var bf = Pack.Flat(body.transform.forward); tr.Append($" ({a:0.0},{l:0.0} f{Vector3.SignedAngle(inward, bf, Vector3.up):0} v{Pack.Flat(body.Rigidbody.linearVelocity).magnitude:0.0}{(body.HasFallen ? " FALLEN" : "")}{(body.IsSliding ? " SLIDE" : "")} m{g.PlayerInput.MoveInput.ServerValue.x:0.0}/{g.PlayerInput.MoveInput.ServerValue.y:0.0}{(g.PlayerInput.StopInput.ServerValue ? "S" : "")})"); }
                    if (a > 0.2f && a < 2.2f && Mathf.Abs(l) < 1.3f) { tHome = t; break; }
                    if (Pack.Flat(body.Rigidbody.linearVelocity).magnitude < 0.3f) { stuck += Time.fixedDeltaTime; maxStuck = Mathf.Max(maxStuck, stuck); } else stuck = 0f;
                    last = Pack.Flat(body.transform.position);
                }
                n++; if (tHome >= 0f) back++;
                Vector3 e = last - mouth;
                log.AppendLine($"escape from along {sp.along:+0.0;-0.0} lat {sp.lat:+0.0;-0.0} facing {(faceIce ? "ice " : "boards")} {(slot ? "puck in slot" : "no puck    ")}: "
                    + (tHome >= 0f ? $"home in {tHome:0.0} s" : $"NOT home in 8 s, ended along {Vector3.Dot(e, inward):+0.0;-0.0} lat {Vector3.Dot(e, net.Right):+0.0;-0.0}, still {maxStuck:0.0} s at most") + (System.Environment.GetEnvironmentVariable("PUCKCONTROL_GOALIETRACE") == "1" ? " |" + tr : ""));
            }
            log.AppendLine($"escape: {back}/{n} back in the crease within 8 s");
            Game.DespawnAllPucks();
        }

        /// <summary>Stand the hand-driven bot somewhere, still.</summary>
        static void Park(Player p, Vector3 at, Vector3 facing)
        {
            if (!p || !p.PlayerBody) return;
            var b = Goalies.BrainOf(p); if (b != null) b.Manual = true;
            var input = p.PlayerInput;
            input.MoveInput.ServerValue = Vector2.zero; input.SprintInput.ServerValue = false; input.SlideInput.ServerValue = false; input.StopInput.ServerValue = false;
            input.StickRaycastOriginAngleInput.ServerValue = new Vector2(80f, 0f);   // blade at its feet, away from the puck
            at.y = p.PlayerBody.transform.position.y;
            p.PlayerBody.Server_Teleport(at, Quaternion.LookRotation(facing));
        }

        /// <summary>The goalie's solid colliders, measured in the net's frame: lateral span and height span.</summary>
        static string Cover(PlayerBody body)
        {
            var net = Rink.Nets[0];
            float minL = float.MaxValue, maxL = float.MinValue, minY = float.MaxValue, maxY = float.MinValue; int n = 0;
            var sb = new StringBuilder();
            foreach (var c in body.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger || !c.enabled) continue;
                Bounds b = c.bounds; n++;
                float l0 = Vector3.Dot(b.center - net.Mouth, net.Right), ext = Mathf.Abs(Vector3.Dot(b.extents, new Vector3(Mathf.Abs(net.Right.x), 0, Mathf.Abs(net.Right.z))));
                minL = Mathf.Min(minL, l0 - ext); maxL = Mathf.Max(maxL, l0 + ext);
                minY = Mathf.Min(minY, b.min.y - Rink.IceY); maxY = Mathf.Max(maxY, b.max.y - Rink.IceY);
                sb.Append($" [{c.name} {c.GetType().Name} lat {l0 - ext:+0.00;-0.00}..{l0 + ext:+0.00;-0.00} y {b.min.y - Rink.IceY:0.00}..{b.max.y - Rink.IceY:0.00}]");
            }
            return $"{n} colliders, lateral {minL:+0.00;-0.00}..{maxL:+0.00;-0.00} m (net is +-{net.HalfWidth:0.00}), height {minY:0.00}..{maxY:0.00} m |{sb}";
        }

        void Done(string why)
        {
            Debug.Log("[PuckControl][Goalie]\n" + log + "[PuckControl][Goalie] " + why);
            Application.Quit(0);
        }
    }
}
