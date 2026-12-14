// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace PuckControl
{
    /// <summary>Server side: one player's training. Owns that player's drill runner and shooter, the net they use and
    /// their one puck. Everything it shows goes to the player's client as messages (`Emit`); it never touches the
    /// HUD, the menu or the records file, which live on the player's own PC.</summary>
    internal sealed class Session
    {
        public readonly Player Player;
        /// <summary>The client that sees this session: the player's own, or this process for the headless tests' bot.</summary>
        public readonly ulong Viewer;
        public readonly Runner Drills;
        public readonly Shooter Shooting;
        public readonly FreeSkate Free;
        public NetInfo Net;
        /// <summary>From the client's Options: start shooting spots with the worked example showing.</summary>
        public bool ExampleByDefault;
        string lastState;

        public Session(Player p, ulong viewer)
        {
            Player = p; Viewer = viewer;
            Drills = new Runner(this);
            Shooting = new Shooter(this);
            Free = new FreeSkate(this);
        }

        public Mode? Active =>
            Drills.State != RunState.Idle ? Mode.Drills : Shooting.State != RunState.Idle ? Mode.Shooting
            : Free.Active ? Mode.FreeSkate : (Mode?)null;

        public void Emit(Msg m) => PuckControl.Net.ToClient(Viewer, m);
        /// <summary>A chat line to this player. Works for players without the mod too.</summary>
        public void Say(string text, string color = "#b8b8b8") => Chat.Send(text, color, Viewer);

        public bool Start(Mode m, int index, out string error)
        {
            if (!Sessions.Allowed(out error)) return false;
            if (m == Mode.FreeSkate) return Free.Begin(out error);
            bool ok = m == Mode.Drills ? Drills.Begin(index, out error) : Shooting.Begin(index, out error);   // each stops the other
            if (ok) Free.Stop();
            if (ok && Goalies.All.Count > 0) { Goalies.Clear(); Say("AI goalies left the nets: drills and shooting spots are timed on an empty net."); }
            return ok;
        }

        /// <summary>`from`: the maker of a shot pack is trying it out, from this shot on.</summary>
        public bool StartCourse(Course c, int? from, out string error)
        {
            if (c == null) { error = "This server can't read that course. It may need a newer " + Pack.Title + "."; return false; }
            if (c.IsPack ? !Shooting.BeginPack(c, from, out error) : !Drills.BeginCourse(c, out error)) return false;
            Free.Stop();
            if (Goalies.All.Count > 0) { Goalies.Clear(); Say("AI goalies left the nets: courses are timed on an empty net."); }
            return true;
        }

        public void Stop() { Drills.Stop(); Shooting.Stop(); Free.Stop(); }

        public void Retry()
        {
            if (Active == Mode.Drills) Drills.Retry();
            else if (Active == Mode.Shooting) Shooting.Retry();
            else if (Active == Mode.FreeSkate) Free.Reset();
        }

        public bool Next(out string error)
        {
            if (!Sessions.Allowed(out error)) return false;
            if (Active == Mode.FreeSkate) { error = "Free skate has no next - pick a drill or shot in the menu."; return false; }
            if (Active == Mode.Shooting) return Shooting.Next(out error);
            return Drills.Next(out error);
        }

        /// <summary>The other net. Restarts what's running there; with nothing running, the next start uses it.</summary>
        public void Flip()
        {
            if (!Rink.Ensure() || Rink.Nets.Count < 2 || Drills.Drill?.Course != null || Shooting.Pack != null) return;   // a course has its own net
            Net = Rink.Nets[(Rink.Nets.IndexOf(Net) + 1) % Rink.Nets.Count];
            if (Active == Mode.Drills) Drills.Begin(Drills.DrillIndex, out _);
            else if (Active == Mode.Shooting) Shooting.Begin(Shooting.Index, out _);
        }

        /// <summary>The net to train on: the one you picked, else the one you face. On a server with others training,
        /// the net fewer of them use, so two players don't skate the same cones.</summary>
        public NetInfo PickNet()
        {
            if (Net != null && Rink.Nets.Contains(Net)) return Net;
            var t = Player.PlayerBody.transform;
            var facing = Rink.NetFacing(t.position, t.forward);
            Net = Rink.Nets.OrderBy(n => Sessions.UsersOf(n, this)).ThenBy(n => n == facing ? 0 : 1).FirstOrDefault();
            return Net;
        }

        /// <summary>Practice (you alone on your own server) clears every puck for each rep, as before. Anywhere with
        /// other players only your own puck is touched. Bots (our goalies, the game's /bots) are connected clients
        /// too, so they don't count: with goalies in net you're still alone.</summary>
        public static void ClearIce(Puck own)
        {
            if (PlayerRegistry.GetPlayers().Count(p => !p.IsBot) <= 1) Game.DespawnAllPucks();
            else Game.Despawn(own);
        }

        public static Puck SpawnPuck(Vector3 at)
        {
            var p = Game.SpawnPuck(at);
            if (p) { p.Server_Freeze(); StickTouches.Of(p); }
            return p;
        }

        public void Tick()
        {
            Drills.Tick();
            Shooting.Tick();
            Free.Tick();
            Publish();
        }

        /// <summary>Send the state when anything the client shows has changed (the running clock is extrapolated
        /// client-side from `elapsed`, so it alone doesn't trigger a send).</summary>
        public void Publish(bool force = false)
        {
            var m = new Msg { t = "state" };
            float elapsed = 0f, left = 0f;
            if (Drills.State != RunState.Idle)
            {
                m.mode = "drills"; m.state = Drills.State.ToString();
                if (Drills.Drill.Course is Course course)
                {
                    m.cid = Drills.Drill.Id;
                    if (course.IsDrill) { m.spot = course.StageIndex; m.shotNo = Drills.Rep; m.receiving = Drills.Receiving; }
                    m.gold = course.Gold; m.silver = course.Silver;
                }
                else m.index = Drills.DrillIndex;
                m.net = Msg.V(Drills.Net.Mouth);
                m.gates = Drills.GatesPassed; m.dribbles = Drills.Dribbles; m.cones = Drills.ConesHit;
                m.hit = Drills.HitCones.ToArray();
                if (Drills.CurrentPuck) m.pid = Drills.CurrentPuck.NetworkObjectId;
                elapsed = Drills.Elapsed;
            }
            else if (Shooting.State != RunState.Idle && Shooting.Setup != null)
            {
                m.mode = "shooting"; m.state = Shooting.State.ToString();
                m.net = Msg.V(Shooting.Net.Mouth);
                if (Shooting.Pack != null) { m.cid = Shooting.Shot.RecordId; m.spot = Shooting.PackShot; m.repeat = Shooting.Repeating; }
                else { m.index = Shooting.Index; m.spot = Shots.All.IndexOf(Shooting.Spot); m.side = Shooting.Side; m.hand = Shooting.Hand; }
                m.shotNo = Shooting.ShotNo; m.goals = Shooting.Goals; m.results = Shooting.Results.ToArray();
                m.example = Shooting.ExampleOn; m.limit = Shooting.Setup.TimeLimit;
                left = Shooting.TimeLeft;
            }
            else if (Free.Active)
            {
                m.mode = "free"; m.state = RunState.Running.ToString();
                m.at = Msg.V(Free.Spot); m.facing = Msg.V(Free.SpotFacing);
            }
            else m.state = RunState.Idle.ToString();
            string sig = PuckControl.Net.Encode(m);
            if (!force && sig == lastState) return;
            lastState = sig;
            if (m.mode == "drills") m.elapsed = elapsed;
            if (m.mode == "shooting") m.left = left;
            Emit(m);
        }
    }

    /// <summary>All sessions on this server, the requests that drive them, and the warmup rule.</summary>
    internal static class Sessions
    {
        static readonly Dictionary<Player, Session> all = new Dictionary<Player, Session>();
        static bool? wasAllowed;
        static string goalieSent;

        public static IEnumerable<Session> All => all.Values;

        public static Session Get(Player p, bool create)
        {
            if (!p) return null;
            if (all.TryGetValue(p, out var s)) return s;
            if (!create) return null;
            ulong viewer = p == Runner.TestPlayer ? Net.LocalId : p.OwnerClientId;
            return all[p] = new Session(p, viewer);
        }

        /// <summary>The session of the player at this process's keyboard (host, or the headless tests' bot).</summary>
        public static Session Mine => Get(Runner.LocalPlayer(), true);

        public static int UsersOf(NetInfo n, Session except) => all.Values.Count(s => s != except && s.Net == n && s.Active != null);

        /// <summary>The player a client speaks for. The headless tests' bot stands in for this process's own client.</summary>
        static Player PlayerFor(ulong clientId)
        {
            if (clientId == Net.LocalId && Runner.TestPlayer) return Runner.TestPlayer;
            return PlayerRegistry.GetPlayerByClientId(clientId);
        }

        /// <summary>Training needs a server, and on a server it's for warmup only: once a game is on, it would put
        /// players and pucks in the way of the match. Practice stays in warmup the whole time.</summary>
        public static bool Allowed(out string why)
        {
            why = null;
            if (!Net.IsServer) { why = "Join a game first (Play > Practice)."; return false; }
            var gm = Game.The<GameManager>();
            if (gm && gm.IsSpawned && gm.Phase != GamePhase.Warmup && gm.Phase != GamePhase.None)
            { why = "Training is only open during warmup."; return false; }
            return true;
        }

        public static void Tick()
        {
            if (!Net.IsServer) { if (all.Count > 0) Clear(); wasAllowed = null; goalieSent = null; return; }
            string g = Goalies.Current;   // the menu's AI GOALIE row, on every modded client
            if (g != goalieSent) { goalieSent = g; Broadcast(new Msg { t = "goalie", action = g }); }
            bool allowed = Allowed(out string why);
            if (wasAllowed != allowed)
            {
                if (wasAllowed == true && !allowed)
                    foreach (var s in all.Values.ToList())
                        if (s.Active != null) { s.Stop(); s.Say("Training stopped: the game is starting.", "#f1c40f"); }
                wasAllowed = allowed;
                Broadcast(new Msg { t = "allowed", allowed = allowed, why = why });
            }
            foreach (var p in all.Keys.ToList())
            {
                var s = all[p];
                if (!p) { s.Stop(); s.Free.Despawn(); all.Remove(p); continue; }   // left the server: their free-skate puck goes too
                s.Tick();
            }
            CourseHost.Sweep();
        }

        public static void Broadcast(Msg m)
        {
            var nm = NetworkManager.Singleton;
            Net.ToClient(Net.LocalId, m);
            if (nm) foreach (var id in nm.ConnectedClientsIds) if (id != Net.LocalId) Net.ToClient(id, m);
        }

        public static void Clear()
        {
            foreach (var s in all.Values) s.Stop();
            all.Clear();
            CourseHost.Clear();
        }

        // ---------- requests ----------

        public static void OnMessage(ulong sender, Msg m)
        {
            if (m.t == "hello")
            {
                Net.MarkModded(sender);
                bool ok = Allowed(out string why);
                Net.ToClient(sender, new Msg { t = "welcome", v = Net.Protocol, ver = Pack.Version, allowed = ok, why = why, courses = true });
                CourseHost.Tell(sender);
                Get(PlayerFor(sender), false)?.Publish(force: true);
                Net.ToClient(sender, new Msg { t = "goalie", action = Goalies.Current });
                return;
            }
            var p = PlayerFor(sender);
            if (!p) return;
            var s = Get(p, true);
            if (m.example.HasValue) s.ExampleByDefault = m.example.Value;
            string err = null;
            switch (m.t)
            {
                case "start":
                    if (!s.Start(ModeOf(m.mode), m.index ?? 0, out err)) s.Say(err, "#e74c3c");
                    break;
                case "course": if (!s.StartCourse(Course.FromCode(m.course), m.index, out err)) s.Say(err, "#e74c3c"); break;
                case "act":   // free skate keys
                    if (m.action == "puck") s.Free.PuckToStick();
                    else if (m.action == "spot") s.Free.SetSpot();
                    break;
                case "stop": s.Stop(); break;
                case "retry": s.Retry(); break;
                case "next": if (!s.Next(out err)) s.Say(err, "#e74c3c"); break;
                case "flip": s.Flip(); break;
                case "example": s.Shooting.ToggleExample(); break;
                case "goalie":
                    string text = Goalies.Command(sender, m.action ?? "", out bool bad);
                    Net.ToClient(sender, new Msg { t = "goalie", action = Goalies.Current, why = text, ok = !bad });
                    break;
                default: Debug.Log($"[PuckControl] Unknown request '{m.t}' from {sender}"); return;
            }
            s.Publish();
        }

        public static Mode ModeOf(string name) => name == "shooting" ? Mode.Shooting : name == "free" ? Mode.FreeSkate : Mode.Drills;
        public static string NameOf(Mode m) => m == Mode.Shooting ? "shooting" : m == Mode.FreeSkate ? "free" : "drills";

        /// <summary>A /pc chat command from any client. The ones about your own records and menu run on your PC, so
        /// the server passes them back to your client.</summary>
        public static bool OnCommand(ulong clientId, string command, string[] args)
        {
            if (command != "/pc" && command != "/puckcontrol") return false;
            var p = PlayerFor(clientId);
            string a = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            if (!Net.HasMod(clientId))
            {
                Chat.Send($"This server runs {Pack.Title}. Subscribe to it on the Steam Workshop and enable it under Mods to train here.", "#f1c40f", clientId);
                return true;
            }
            if (a == "" || a == "help" || a == "list" || a == "menu" || a == "reset")
            {
                Net.ToClient(clientId, new Msg { t = "cmd", action = a });
                return true;
            }
            if (a == "goalie" || a == "goalies")
            {
                string text = Goalies.Command(clientId, args.Length > 1 ? args[1].ToLowerInvariant() : "", out bool bad);
                Chat.Send(text, bad ? "#e74c3c" : "#b8b8b8", clientId);
                return true;
            }
            var s = Get(p, true);
            if (s == null) { Chat.Send("Pick a team and a skater position first (P).", "#e74c3c", clientId); return true; }
            string err;
            switch (a)
            {
                case "shoot":
                case "shooting":
                {
                    string which = args.Length > 1 ? args[1].ToLowerInvariant() : "1";
                    int si = Shots.IndexOf(which);
                    if (si < 0) { s.Say("No shot called '" + which + "'. Try /pc list", "#e74c3c"); break; }
                    if (!s.Start(Mode.Shooting, si, out err)) s.Say(err, "#e74c3c");
                    break;
                }
                case "free":
                case "freeskate":
                case "skate":
                    if (!s.Start(Mode.FreeSkate, 0, out err)) s.Say(err, "#e74c3c");
                    break;
                case "next": if (!s.Next(out err)) s.Say(err, "#e74c3c"); break;
                case "retry": s.Retry(); break;
                case "stop": s.Stop(); s.Say("Stopped."); break;
                case "flip": s.Flip(); s.Say("Switched to the other net."); break;
                default:
                    int idx = Pack.IndexOf(a);
                    if (idx < 0) { s.Say("No drill called '" + a + "'. Try /pc list", "#e74c3c"); break; }
                    if (!s.Start(Mode.Drills, idx, out err)) s.Say(err, "#e74c3c");
                    break;
            }
            s.Publish();
            return true;
        }
    }

    /// <summary>Per frame: the transport, then every session (server only).</summary>
    internal sealed class ServerLoop : MonoBehaviour
    {
        void Awake()
        {
            Net.OnServerMessage = Sessions.OnMessage;
            Net.OnClientMessage = View.OnMessage;
        }

        void Update()
        {
            try
            {
                Net.Poll();
                Sessions.Tick();
            }
            catch (System.Exception e) { Debug.LogError("[PuckControl] " + e); }
        }

        void OnDestroy() => Sessions.Clear();
    }
}
