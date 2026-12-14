// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace PuckControl
{
    /// <summary>Client side: your drill as the server last reported it, with the clock run on locally. The HUD reads this.</summary>
    internal sealed class DrillView
    {
        public RunState State = RunState.Idle;
        public int DrillIndex = -1;
        /// <summary>One of the mod's own drills, or somebody's course.</summary>
        public Drill Drill { get; internal set; }
        public Layout Layout;
        public NetInfo Net;
        public Frame Frame;
        public int GatesPassed, ConesHit, Dribbles, Rep;
        public bool Receiving;
        /// <summary>Your best run of this drill to race (see Ghost.cs). Lives here, on your PC, with your records.</summary>
        public GhostDriver Ghost;
        public float? Split => Ghost?.Split;
        public readonly HashSet<int> HitCones = new HashSet<int>();
        internal float elapsed, at;
        public float Elapsed => State == RunState.Running ? elapsed + (Time.time - at) : elapsed;
    }

    /// <summary>Client side: your shooting round as the server last reported it.</summary>
    internal sealed class ShotView
    {
        public RunState State = RunState.Idle;
        public int Index = -1;
        public Shot Shot => Pack != null ? Spot : Index >= 0 && Index < Shots.All.Count ? Shots.All[Index] : null;
        /// <summary>The shot pack you're playing and which of its shots is up (see Course.Shots).</summary>
        public Course Pack => Spot?.Pack;
        public int PackShot;
        public int Round => Pack != null ? Pack.Shots.Count : Shots.RoundShots;
        public Shot Spot;
        public ShotSetup Setup;
        public NetInfo Net;
        public int Side, Hand, ShotNo, Goals;
        public readonly List<bool> Results = new List<bool>();
        public bool ExampleOn, Repeating;
        public bool ExampleVisible => ExampleOn && State == RunState.Ready;
        internal float left, at;
        public float TimeLeft => State == RunState.Running ? left - (Time.time - at) : left;
    }

    /// <summary>Client side: free skate's reset spot as the server last reported it.</summary>
    internal sealed class FreeView
    {
        public bool Active;
        public Vector3 Spot, Facing;
    }

    /// <summary>
    /// Client side of the mod: what you see and keep. It mirrors your session from the server's state messages,
    /// draws the markers and the worked example on your screen, keeps your medals and best times in your own
    /// records file, and turns your keys and menu clicks into requests. The same code runs in Practice (where the
    /// server is this same process) and on any server running the mod.
    /// </summary>
    internal static class View
    {
        public static readonly DrillView Drills = new DrillView();
        public static readonly ShotView Shooting = new ShotView();
        public static readonly FreeView Free = new FreeView();

        /// <summary>The server runs the mod and answered our hello.</summary>
        public static bool Available { get; private set; }
        /// <summary>The server lets you train right now (warmup). WhyNot says why not.</summary>
        public static bool Allowed { get; private set; }
        public static string WhyNot { get; private set; }
        public static string ServerVersion { get; private set; }
        /// <summary>The server can put courses on the ice (older versions can't).</summary>
        public static bool Courses { get; private set; }
        /// <summary>The course standing on the ice, whoever is skating it.</summary>
        public static Course Placed { get; private set; }
        /// <summary>The course you're trying out from the builder: its runs don't count as attempts or medals.</summary>
        public static string Testing;
        public static bool IsTest => Testing != null && (Drills.Drill?.Id ?? Shooting.Spot?.RecordId) == Testing;
        /// <summary>The server's AI goalie level ("off", "easy", "normal", "hard"), for the menu.</summary>
        public static string Goalie = "off";

        public static Mode? Active =>
            Drills.State != RunState.Idle ? Mode.Drills : Shooting.State != RunState.Idle && Shooting.Setup != null ? Mode.Shooting
            : Free.Active ? Mode.FreeSkate : (Mode?)null;

        static bool listening;
        static int hellos;
        static float nextHello;
        const int MaxHellos = 6;

        /// <summary>Can you start something? If not, `why` is what to tell you.</summary>
        public static bool CanTrain(out string why)
        {
            why = null;
            var nm = NetworkManager.Singleton;
            if (!nm || !nm.IsListening) { why = "Join a game first (Play > Practice)."; return false; }
            if (!Available)
            {
                why = hellos >= MaxHellos ? $"This server doesn't run {Pack.Title}. Use Practice, or a server with it installed." : $"Connecting to {Pack.Title} on this server...";
                return false;
            }
            if (!Allowed) { why = WhyNot ?? "Training isn't open right now."; return false; }
            return true;
        }

        // ---------- requests ----------

        public static void Request(string t, Mode? mode = null, int? index = null, string action = null)
        {
            var m = new Msg { t = t, index = index, action = action, example = Store.Config.ExampleByDefault };
            if (mode != null) m.mode = Sessions.NameOf(mode.Value);
            Net.ToServer(m);
        }

        /// <summary>`test`: you're trying it out from the builder; with a shot pack, from this shot on.</summary>
        public static bool StartCourse(Course c, int? test, out string why)
        {
            if (!CanTrain(out why)) return false;
            if (!Courses) { why = $"This server's {Pack.Title} is too old for courses. Use Practice."; return false; }
            Testing = test != null ? c.Key : null;
            Net.ToServer(new Msg { t = "course", course = c.ToCode(), index = c.IsPack ? test : null });
            return true;
        }

        // ---------- per frame ----------

        public static void Tick()
        {
            var nm = NetworkManager.Singleton;
            bool now = nm && nm.IsListening;
            if (now != listening)
            {
                listening = now; Reset();
                if (!now) { Controls.ResetGreeting(); Menu.Close(); }   // left a server: the next one greets you again
            }
            if (!now) return;
            if (!Available && hellos < MaxHellos && Time.unscaledTime >= nextHello && (nm.IsServer || nm.IsConnectedClient))
            {
                hellos++; nextHello = Time.unscaledTime + 2f;
                Net.ToServer(new Msg { t = "hello", v = Net.Protocol, ver = Pack.Version });
            }
            Markers.TickCourse();
            Markers.Tick();
            if (Drills.State == RunState.Running && Drills.Ghost != null) Drills.Ghost.OnTick(Drills.Elapsed);
        }

        internal static void Reset()
        {
            Available = false; Allowed = false; WhyNot = null; ServerVersion = null; Goalie = "off";
            hellos = 0; nextHello = 0f;
            Courses = false; Placed = null; Testing = null; early = null;
            SetIdle();
            Markers.SyncCourse();
        }

        /// <summary>No drill on any more: the ghost goes with it.</summary>
        static void ClearDrill()
        {
            Drills.State = RunState.Idle; Drills.DrillIndex = -1; Drills.Drill = null; Drills.Layout = null;
            Drills.Ghost?.OnStop(); Drills.Ghost = null;
        }

        static void ClearShooting() { Shooting.State = RunState.Idle; Shooting.Index = -1; Shooting.Setup = null; Shooting.Spot = null; }

        static void SetIdle()
        {
            ClearDrill();
            ClearShooting();
            Free.Active = false;
            Markers.Clear();
            Hud.Hide();
        }

        // ---------- messages from the server ----------

        public static void OnMessage(Msg m)
        {
            switch (m.t)
            {
                case "welcome":
                    Available = true;
                    ServerVersion = m.ver; Courses = m.courses == true;
                    Allowed = m.allowed ?? false; WhyNot = m.why;
                    if (m.v != Net.Protocol)
                        Chat.Local($"This server runs {Pack.Title} {m.ver}, you have {Pack.Version}. Update both if something looks off.", "#f1c40f");
                    break;
                case "allowed":
                    Allowed = m.allowed ?? false; WhyNot = m.why;
                    if (!Allowed && Menu.IsOpen) Menu.Close();
                    break;
                case "state": OnState(m); break;
                case "course":
                    Placed = string.IsNullOrEmpty(m.course) ? null : Course.FromCode(m.course)?.At(m.index ?? 0);
                    Markers.SyncCourse();
                    if (Placed != null && early != null) OnState(early);
                    else if (Placed == null && !string.IsNullOrEmpty(m.course)) Chat.Local($"There's a course on the ice that needs the same {Pack.Title} as the server. Update it to see it.", "#e74c3c");
                    break;
                case "defenders": Markers.Guards(m.at); break;
                case "attempt": if (!string.IsNullOrEmpty(m.id) && m.id != Testing) Store.Get(m.id).Attempts++; break;
                case "pulse": Hud.Pulse(); break;
                case "drill": OnDrillResult(m); break;
                case "shot": OnShotResult(m); break;
                case "spot": Hud.ShowBanner("Spot saved", $"{Store.Config.RetryKey} brings you back here", 1.4f); break;
                case "banner": Hud.ShowBanner(m.title ?? "", m.sub ?? "", m.secs ?? 1.5f, Hex(m.color)); break;
                case "cmd": Commands.Local(m.action ?? ""); break;
                case "goalie":
                    Goalie = m.action ?? "off";
                    if (m.why != null) Menu.Status(m.why.ToUpperInvariant(), 4f, m.ok == false);
                    Menu.OnGoalie();
                    break;
            }
        }

        /// <summary>You're on a course that isn't here yet: a big one travels in pieces, and the small messages can overtake it.</summary>
        static Msg early;

        static void OnState(Msg m)
        {
            early = null;
            var was = Active;
            var wasDrill = Drills.State;
            if (m.mode != "free") Free.Active = false;
            if (m.mode == "drills")
            {
                ClearShooting();
                var d = Drills;
                NetInfo net = NetNear(m.net);
                int idx = m.index ?? -1, gatesBefore = d.GatesPassed;
                if (m.cid != null && Placed?.Key == m.cid && Placed.IsDrill && m.spot != Placed.StageIndex)
                { early = m; return; }
                if (idx != d.DrillIndex || (d.Drill?.Course?.IsDrill == true && d.Drill.Course.StageIndex != m.spot) || (d.Drill?.Course != null ? d.Drill.Id : null) != m.cid || net != d.Net || d.Layout == null)
                {
                    ClearDrill();
                    d.DrillIndex = idx; d.Net = net;
                    d.Drill = m.cid == null ? (idx >= 0 && idx < Pack.Drills.Count ? Pack.Drills[idx] : null)
                        : Placed?.Key == m.cid ? Placed.ToDrill() : null;
                    d.Frame = net == null ? null : d.Drill?.Course != null ? CourseRules.MakeFrame() : new Frame(net);
                    d.Layout = d.Frame == null || d.Drill == null ? null : d.Drill.Course != null ? d.Drill.Build(d.Frame) : Pack.BuildLayout(d.Drill, d.Frame);
                    if (d.Layout != null && !IsTest && d.Drill.Course?.IsDrill != true) d.Ghost = new GhostDriver(d.Drill.Id, d.Frame, d.Layout.Start);
                    gatesBefore = 0; wasDrill = RunState.Idle;
                }
                // Players can share colliders for the same layout with different medal targets.
                if (d.Drill?.Course != null)
                {
                    d.Drill.Gold = m.gold ?? d.Drill.Course.Gold;
                    d.Drill.Silver = m.silver ?? d.Drill.Course.Silver;
                }
                d.State = Parse(m.state);
                d.Rep = m.shotNo ?? 0; d.Receiving = m.receiving == true;
                d.GatesPassed = m.gates ?? 0; d.ConesHit = m.cones ?? 0; d.Dribbles = m.dribbles ?? 0;
                d.HitCones.Clear(); if (m.hit != null) foreach (int i in m.hit) d.HitCones.Add(i);
                d.elapsed = m.elapsed ?? 0f; d.at = Time.time;
                if (d.Layout == null)
                {
                    if (m.cid != null && m.cid != Placed?.Key) early = m;
                    SetIdle(); return;
                }
                if (wasDrill == RunState.Ready && d.State == RunState.Running) Hud.ShowBanner("", "", 0f);   // go: eyes on the ice
                var ghost = d.Ghost;
                if (ghost != null)
                {
                    if (wasDrill == RunState.Running && d.State == RunState.Ready) ghost.OnResult(false, 0f);   // retry mid-rep: keep nothing
                    if (wasDrill != RunState.Running && d.State == RunState.Running) ghost.OnRepStart(d.Frame, Runner.LocalPlayer(), FindPuck(m.pid));
                    // the message where `gates` goes up carries the server's clock at that moment: the exact split
                    if (d.State == RunState.Running) for (int i = gatesBefore; i < d.GatesPassed; i++) ghost.OnGate(i, d.elapsed);
                }
            }
            else if (m.mode == "shooting")
            {
                ClearDrill();
                var s = Shooting;
                NetInfo net = NetNear(m.net);
                int idx = m.index ?? -1, spot = m.spot ?? -1, side = m.side ?? 1, hand = m.hand ?? 1;
                if (m.cid != null)
                {
                    if (s.Pack?.Key != m.cid || s.PackShot != spot || net != s.Net || s.Setup == null)
                    {
                        var f = Placed?.Key == m.cid && spot >= 0 && spot < Placed.Shots.Count ? CourseRules.MakeFrame() : null;
                        s.Index = -1; s.Net = net; s.PackShot = spot; s.Spot = f == null ? null : Placed.ToShot();
                        s.Setup = f == null ? null : Placed.ToSetup(spot, f);
                    }
                }
                else if (Spots(spot) is var spotShot && (idx != s.Index || net != s.Net || spotShot != s.Spot || side != s.Side || hand != s.Hand || s.Setup == null))
                {
                    s.Index = idx; s.Net = net; s.Spot = spotShot; s.Side = side; s.Hand = hand;
                    s.Setup = net != null && spotShot?.Build != null ? spotShot.Build(new Frame(net), side, hand) : null;
                }
                s.State = Parse(m.state);
                s.ShotNo = m.shotNo ?? 0; s.Goals = m.goals ?? 0;
                s.Results.Clear(); if (m.results != null) s.Results.AddRange(m.results);
                s.ExampleOn = m.example ?? false;
                s.Repeating = m.repeat == true;
                s.left = m.left ?? 0f; s.at = Time.time;
                if (s.Setup == null)
                {
                    if (m.cid != null && m.cid != Placed?.Key) early = m;
                    SetIdle(); return;
                }
            }
            else if (m.mode == "free")
            {
                ClearDrill();
                ClearShooting();
                Free.Active = true; Free.Spot = Msg.V(m.at); Free.Facing = Msg.V(m.facing);
            }
            else
            {
                if (was != null) SetIdle();
                return;
            }
            if (was != Active && Active != null) Menu.Tab = Modes.Tab(Active.Value);
            Markers.Sync();
        }

        static Shot Spots(int i) => i >= 0 && i < Shots.All.Count ? Shots.All[i] : null;

        static Puck FindPuck(ulong? id)
        {
            var sm = NetworkManager.Singleton ? NetworkManager.Singleton.SpawnManager : null;
            return id.HasValue && sm != null && sm.SpawnedObjects.TryGetValue(id.Value, out var no) && no ? no.GetComponent<Puck>() : null;
        }

        static RunState Parse(string s) => System.Enum.TryParse<RunState>(s, out var r) ? r : RunState.Idle;

        /// <summary>The server names the net by where its mouth is; each side measures the rink itself.</summary>
        static NetInfo NetNear(float[] mouth)
        {
            if (mouth == null || !Rink.Ensure()) return null;
            Vector3 p = Msg.V(mouth);
            return Rink.Nets.OrderBy(n => (n.Mouth - p).sqrMagnitude).FirstOrDefault();
        }

        static void OnDrillResult(Msg m)
        {
            var d = Drills.Drill?.Id == m.id ? Drills.Drill : Pack.Drills.FirstOrDefault(x => x.Id == m.id);
            if (d == null) return;
            float time = m.time ?? 0f;
            var ghost = Drills.Ghost;
            if (ghost != null && Drills.Drill == d)
            {
                // a last gate crossed on the finishing frame only shows in the next state: count it here first
                if (m.gates.HasValue) for (int i = Drills.GatesPassed; i < m.gates.Value; i++) ghost.OnGate(i, time);
                ghost.OnResult(m.ok == true, time);
            }
            if (m.ok != true)
            {
                Hud.ShowBanner("Again", m.why ?? "", Runner.FailPause, new Color(1f, 0.45f, 0.4f));
                return;
            }
            int cones = m.cones ?? 0;
            if (IsTest) { Builder.Finished(time); return; }
            var rec = Store.Get(d.Id);
            Medal medal = d.Gold > 0f ? Pack.MedalFor(d, time, cones) : Medal.Bronze;
            bool pb = rec.Best <= 0f || time < rec.Best;
            bool firstClear = rec.Clears == 0;
            if (pb) rec.Best = time;
            if (medal > rec.Medal) rec.Medal = medal;
            rec.Clears++;
            Store.Save();

            string sub = $"{time:0.0}s" + (pb ? "  ·  new best" : $"  ·  best {rec.Best:0.0}s");
            if (cones > 0) sub += $"  ·  {cones} cone{(cones == 1 ? "" : "s")} hit";
            if (firstClear && d.Course == null) sub += $"  ·  {Store.Config.NextKey} = next drill";
            Hud.ShowBanner(medal.ToString().ToUpper(), sub, Runner.ClearPause, Hud.MedalColor(medal));
            if (Store.Config.ResultsInChat) Chat.Local($"{d.Name}: {medal} in {time:0.0}s{(pb ? " (new best)" : "")}", "#2ecc71");
        }

        static void OnShotResult(Msg m)
        {
            int goals = m.goals ?? 0, shotNo = m.shotNo ?? 0;
            bool goal = m.ok == true;
            var pack = Shooting.Pack?.Key == m.id ? Shooting.Spot : null;
            bool test = m.id != null && m.id == Testing;
            int round = pack != null ? pack.Pack.Shots.Count : Shots.RoundShots;
            if (test || shotNo < round)
            {
                Hud.ShowBanner(goal ? "GOAL" : "Miss", goal ? test ? "" : $"{goals}/{shotNo}" : m.why ?? "", Shooter.ShotPause,
                    goal ? new Color(0.35f, 1f, 0.55f) : new Color(1f, 0.45f, 0.4f));
                if (test && goal) Builder.Scored(m.spot ?? -1);
                return;
            }
            var shot = pack ?? Shots.All.FirstOrDefault(s => s.RecordId == m.id);
            if (shot == null) return;
            var rec = Store.Get(shot.RecordId);
            Medal medal = Shots.MedalFor(goals, round);
            bool pb = goals > rec.Best;
            if (pb) rec.Best = goals;
            if (medal > rec.Medal) rec.Medal = medal;
            rec.Clears++;
            Store.Save();
            if (medal == Medal.Gold) Menu.RequestRate(Shooter.RoundPause);   // once ever, after the result banner
            string sub = $"{goals}/{round} goals" + (pb ? "  ·  new best" : $"  ·  best {rec.Best:0}/{round}");
            Hud.ShowBanner(medal == Medal.None ? "Round over" : medal.ToString().ToUpper(), sub, Shooter.RoundPause, Hud.MedalColor(medal));
            if (Store.Config.ResultsInChat) Chat.Local($"{shot.Name}: {goals}/{round}{(medal != Medal.None ? $" ({medal})" : "")}{(pb ? " - new best" : "")}", "#2ecc71");
        }

        static Color? Hex(string c) => !string.IsNullOrEmpty(c) && ColorUtility.TryParseHtmlString(c, out var col) ? col : (Color?)null;
    }

    /// <summary>Client side: the markers on your ice, built from the layout or shot setup your client works out from
    /// the state (same drill, same net = same geometry on every machine). Nobody else sees them. Everything drawn is
    /// the game's own: its tutorial markers (glowing areas, route ribbon) and copies of its cone, puck
    /// shooter and puck meshes, without their physics.</summary>
    internal static class Markers
    {
        const string Source = "PuckAcademy";
        static readonly Color GateColor = new Color(0.2f, 1f, 0.45f);
        static readonly Color LaneColor = new Color(0.25f, 0.6f, 1f);
        static readonly Color TargetColor = new Color(1f, 0.85f, 0.1f);
        static readonly Color StartColor = new Color(0.25f, 0.6f, 1f);
        const float StartRadius = 0.7f, GateDepth = 0.4f;
        const float FloorHeight = 0.12f;   // markers you stand in stay on the ice: at full height they tint your whole view

        static GameObject root;
        static readonly List<Renderer[]> cones = new List<Renderer[]>();
        static int conesDown;
        static readonly List<MarkerArea> areas = new List<MarkerArea>();
        static object builtFor;   // the Layout or ShotSetup on the ice now
        static int gatesShown;    // gates passed when the areas were last drawn
        static bool exampleOn, routed;
        static GhostView demo;
        static Frame demoFrame;
        static int demoHand;
        static float demoClock;

        /// <summary>Things on the ice now: model parts, areas and the route.</summary>
        public static int Parts => (root ? root.GetComponentsInChildren<Renderer>(true).Length : 0) + areas.Count + (routed ? 1 : 0);

        public static void Clear()
        {
            scene?.Show(-1, System.Array.Empty<int>());
            if (builtFor == null) return;
            if (root) Object.Destroy(root);
            root = null;
            demo?.Destroy(); demo = null;
            cones.Clear();
            builtFor = null;
            exampleOn = false;
            areas.Clear(); ShowAreas();
            Route(null);
        }

        /// <summary>After each state: build the markers if the drill / spot changed, then update them.</summary>
        public static void Sync()
        {
            var d = View.Drills; var s = View.Shooting;
            if (d.State != RunState.Idle && d.Layout != null)
            {
                if (d.Drill.Course != null)
                {
                    if (builtFor != d.Layout) Begin(d.Layout, "PuckControl_Drill");
                    scene?.Show(d.GatesPassed < d.Layout.Gates.Count ? d.Layout.Gates[d.GatesPassed].Step : d.Layout.Steps, d.HitCones);
                    return;
                }
                if (builtFor != d.Layout) BuildDrill(d.Layout);
                if (gatesShown != d.GatesPassed) DrillAreas(d.Layout, d.Net, d.GatesPassed);
                if (conesDown != d.HitCones.Count) StandCones(d.Layout, d.HitCones);
            }
            else if (s.State != RunState.Idle && s.Setup != null)
            {
                if (builtFor != s.Setup) BuildShot(s.Setup);
                if (exampleOn != s.ExampleVisible) ShowExample(s.Setup, s.Net, s.Hand, s.ExampleVisible);
            }
            else if (View.Free.Active)
            {
                var f = View.Free;
                if (!(builtFor is Vector3 at) || at != f.Spot + f.Facing * 1000f) BuildSpot(f.Spot, f.Facing);
            }
            else Clear();
        }

        // ---------- courses ----------

        static CourseScene scene;

        /// <summary>The course on the ice, for everyone who can see it. The one skating it also gets its gates lit in order.</summary>
        public static void SyncCourse()
        {
            scene?.Destroy(); scene = null;
            if (View.Placed == null) return;
            var f = CourseRules.MakeFrame();
            if (f != null) scene = new CourseScene(View.Placed, f);
            ShowCourse(!Builder.IsOpen);
            Sync();
        }

        public static void Guards(float[] at) => scene?.Guards(at);
        public static void TickCourse() => scene?.Tick();

        /// <summary>The builder draws its own copy over this one.</summary>
        public static void ShowCourse(bool on) { if (scene?.Root) scene.Root.gameObject.SetActive(on); }

        static void Begin(object what, string name)
        {
            Clear();
            builtFor = what;
            gatesShown = -1; conesDown = 0;
            root = new GameObject(name);
        }

        /// <summary>Free skate: the reset spot, with a short route the way you'll face.</summary>
        static void BuildSpot(Vector3 spot, Vector3 facing)
        {
            Begin(spot + facing * 1000f, "PuckControl_FreeSkate");   // spot and facing in one key: rebuilt when either moves
            areas.Add(Spot(spot)); ShowAreas();
            Route(new[] { Lift(spot + facing * (StartRadius + 0.1f)), Lift(spot + facing * (StartRadius + 1.6f)) });
        }

        // ---------- drills ----------

        static void BuildDrill(Layout layout)
        {
            Begin(layout, "PuckControl_Drill");
            var prefab = PropCatalog.GetPrefab(PropType.Cone);
            foreach (var c in layout.Cones) cones.Add(Model(prefab, "cone", Lift(c), Quaternion.identity));
        }

        /// <summary>The next gate bright and the two after it fading out (like the game's tutorial checkpoints), the
        /// lane, your start, and the net once every gate is passed.</summary>
        static void DrillAreas(Layout layout, NetInfo net, int passed)
        {
            gatesShown = passed;
            areas.Clear();
            areas.Add(Spot(layout.Start));
            if (layout.HasLane)
            {
                Vector3 along = Pack.Flat(layout.LaneB - layout.LaneA);
                areas.Add(Box(Lift((layout.LaneA + layout.LaneB) * 0.5f), along, layout.LaneHalfWidth * 2f, along.magnitude, LaneColor, 0.6f, FloorHeight));
            }
            float opacity = 1f;
            for (int i = Mathf.Max(0, passed); i < layout.Gates.Count && i <= passed + 2; i++, opacity *= 0.5f)
            {
                var g = layout.Gates[i];
                Vector3 across = Pack.Flat(g.B - g.A);
                areas.Add(Box(Lift((g.A + g.B) * 0.5f), Vector3.Cross(Vector3.up, across), across.magnitude, GateDepth, GateColor, opacity));
            }
            if (layout.FinishInNet && net != null && passed >= layout.Gates.Count)
                areas.Add(Box(Lift(net.Mouth), net.Out, net.HalfWidth * 2f, 0.2f, TargetColor, 1f, net.Height));
            ShowAreas();
        }

        // ---------- shooting + the worked example ----------

        static void BuildShot(ShotSetup setup)
        {
            Begin(setup, "PuckControl_Shot");
            areas.Add(Spot(setup.Start)); ShowAreas();
            if (setup.IsPass)   // the pass comes out of a puck shooter: its muzzle over the puck
            {
                var prefab = PropCatalog.GetPrefab(PropType.PuckShooter);
                var turn = Quaternion.LookRotation(Pack.Flat(setup.PuckVelocity), Vector3.up);
                var muzzle = Models.Outlet(prefab);
                Model(prefab, "puck shooter", Lift(setup.Puck) - turn * muzzle, turn);
            }
        }

        /// <summary>The example: a ghost of your skater acts the shot out on a loop, with the puck's route as arrows
        /// and the part of the net to shoot at as a gate.</summary>
        static void ShowExample(ShotSetup setup, NetInfo net, int hand, bool on)
        {
            exampleOn = on;
            demo?.Destroy(); demo = null;
            demoFrame = on ? new Frame(net) : null; demoHand = hand;
            areas.Clear(); areas.Add(Spot(setup.Start));
            if (on) areas.Add(Target(setup, net));
            ShowAreas();
            Route(on ? Demo.Route(setup).ConvertAll(Lift) : null);
        }

        /// <summary>The third of the net around the aim point, between the posts.</summary>
        static MarkerArea Target(ShotSetup setup, NetInfo net)
        {
            float width = net.HalfWidth * 0.65f, room = net.HalfWidth - 0.1f - width * 0.5f;
            float across = Mathf.Clamp(Vector3.Dot(setup.Aim - net.Mouth, net.Right), -room, room);
            return Box(Lift(net.Mouth + net.Right * across - net.Out * 0.2f), net.Out, width, 0.2f, GateColor, 1f, net.Height);
        }

        public static void Tick()
        {
            var setup = View.Shooting.Setup;
            if (!exampleOn || setup == null || builtFor != setup) return;
            var you = Runner.LocalPlayer();
            if (demo == null)
            {
                if (!you || !you.PlayerBody || !you.Stick) return;   // still getting dressed
                demo = new GhostView(you, Game.PuckPrefab, Demo.Build(setup, demoFrame, demoHand, new StickGrip(you)), demo: true);
                demoClock = 0f;
            }
            else demoClock += Time.deltaTime;
            bool again = demoClock > demo.Run.Time;
            if (again) demoClock = 0f;
            demo.Show(true, demoClock, demoFrame, you);
            if (again) demo.Rewind();
        }

        /// <summary>Capture hooks: how far through its run the demo is (0-1), and the fade as seen from a capture camera.</summary>
        internal static float DemoPhase => demo == null ? -1f : demoClock / demo.Run.Time;
        internal static void FadeDemo(Vector3 eye) => demo?.FadeFrom(eye);

        // ---------- the game's markers and models ----------

        static Vector3 Lift(Vector3 p) { p.y = Rink.IceY; return p; }

        static MarkerArea Spot(Vector3 at)
        {
            float d = StartRadius * 2f;
            return new MarkerArea(MarkerShape.Cylinder, Lift(at), Quaternion.identity, new Vector2(d, d), 1f, StartColor, FloorHeight);
        }

        static MarkerArea Box(Vector3 at, Vector3 forward, float width, float depth, Color c, float opacity = 1f, float? height = null)
            => new MarkerArea(MarkerShape.Box, at, Quaternion.LookRotation(Pack.Flat(forward), Vector3.up), new Vector2(width, depth), opacity, c, height);

        static void ShowAreas() => EventManager.Trigger(new AreaMarkersChangeRequested(Source, areas));

        static void Route(IReadOnlyList<Vector3> points)
        {
            routed = points != null;
            EventManager.Trigger(new PathMarkerChangeRequested(Source, points ?? System.Array.Empty<Vector3>()));
        }

        /// <summary>A copy of a game prefab's meshes standing at `at`: no colliders, scripts or network parts.</summary>
        static Renderer[] Model(Component prefab, string what, Vector3 at, Quaternion turn, Transform parent = null)
        {
            if (!prefab) { Debug.LogError($"[PuckControl] The game's {what} model wasn't found, so it's not drawn"); return System.Array.Empty<Renderer>(); }
            var copy = new GameObject("PC_" + what);
            copy.transform.SetParent(parent ? parent : root.transform, false);
            copy.transform.SetPositionAndRotation(at, turn);
            var kept = new List<Renderer>();
            foreach (var r in MeshCopyUtils.CopyMeshes(prefab.transform, copy.transform))
            {
                string shader = r.sharedMaterial && r.sharedMaterial.shader ? r.sharedMaterial.shader.name : "";
                if (shader.StartsWith("TextMeshPro") || shader.Contains("Shadow")) Object.Destroy(r.gameObject);   // e.g. the puck's 10 m height-shadow plane
                else kept.Add(r);
            }
            return kept.ToArray();
        }

        /// <summary>A cone you hit lies on its side, knocked away from the start; the rest stand.</summary>
        static void StandCones(Layout layout, ICollection<int> hit)
        {
            conesDown = hit.Count;
            var prefab = PropCatalog.GetPrefab(PropType.Cone);
            if (!prefab) return;
            var size = prefab.LocalBounds;
            float half = size.extents.x;
            for (int i = 0; i < cones.Count; i++)
            {
                if (cones[i].Length == 0) continue;
                var t = cones[i][0].transform.parent;
                t.SetPositionAndRotation(Lift(layout.Cones[i]), Quaternion.identity);
                if (!hit.Contains(i)) continue;
                Vector3 away = Pack.Flat(layout.Cones[i] - layout.Start).normalized;
                // over the edge of its base, until the narrow top touches the ice too
                t.rotation = Quaternion.LookRotation(away, Vector3.up);
                t.RotateAround(t.position + away * half, t.right, 90f + Mathf.Atan2(half * 0.7f, size.size.y) * Mathf.Rad2Deg);
            }
        }

        static Material[] Same(Material m, int n)
        {
            var a = new Material[n];
            for (int i = 0; i < n; i++) a[i] = m;
            return a;
        }

        /// <summary>Self-test hooks: build and tear down a layout's / setup's markers without a player.</summary>
        internal static int TestViz(Layout layout, NetInfo n)
        {
            BuildDrill(layout);
            DrillAreas(layout, n, 0);
            int parts = Parts;
            DrillAreas(layout, n, layout.Gates.Count);
            if (layout.Cones.Count != cones.Count || cones.Exists(c => c.Length == 0)) parts = 0;
            Clear();
            return parts;
        }

        internal static int TestViz(ShotSetup s, NetInfo n, int hand)
        {
            BuildShot(s);
            ShowExample(s, n, hand, true);
            int parts = Parts;
            Clear();
            return parts;
        }
    }
}
