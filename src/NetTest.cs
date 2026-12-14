// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace PuckControl
{
    /// <summary>Joining without Puck's backend, which can't vouch for a made-up Steam id (headless checks only).</summary>
    internal static class NoBackend
    {
        /// <summary>Puck only starts a server by itself in the separate dedicated server build, so the checks start one:
        /// PUCK_SERVER_CONFIG as that build reads it, never registered with the backend.</summary>
        public static IEnumerator StartServer()
        {
            PatchServer();
            yield return new WaitUntil(() => NetworkManager.Singleton && Game.The<ServerManager>() && Game.The<ServerManager>().UnityTransport);
            yield return new WaitForSecondsRealtime(3f);   // the game opens the locker room first
            var sm = Game.The<ServerManager>();
            sm.ServerConfig = JsonConvert.DeserializeObject<ServerConfig>(System.Environment.GetEnvironmentVariable("PUCK_SERVER_CONFIG") ?? "{}");
            sm.ServerConfig.mods = new ModConfig[0];
            AccessTools.Method(typeof(ServerManager), "StartServer").Invoke(sm, new object[] { sm.ServerConfig.port, false });
        }

        public static void PatchServer() =>
            new Harmony("fyi.mnpl.puckcontrol.testserver").Patch(AccessTools.Method(typeof(ServerManager), "Authenticate"),
                prefix: new HarmonyMethod(typeof(NoBackend), nameof(AcceptInstead)));

        /// <summary>Signed in, as far as the game's own "host a game" buttons care.</summary>
        public static void SignIn(string steamId)
        {
            object state = GlobalStateManager.PlayerState;   // a struct: set the property on the box
            AccessTools.Property(typeof(PlayerState), "PlayerData").SetValue(state, Player(steamId));
            AccessTools.Method(typeof(BackendManager), "SetPlayerState").Invoke(null, new[] { state });
        }

        static PlayerData Player(string steamId) => new PlayerData
        {
            steamId = steamId, username = "Headless", number = 42,
            items = new PlayerItem[0], mutes = new PlayerMute[0], bans = new PlayerBan[0], cooldowns = new PlayerCooldown[0],
        };

        static bool AcceptInstead() { AcceptServer(); return false; }

        public static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(ConnectionApprovalManager), "StartApproval"),
                    prefix: new HarmonyMethod(typeof(NoBackend), nameof(Approve)));
            h.Patch(AccessTools.Method(typeof(ConnectionApprovalManager), "RequestHostJoinTicket"),
                    prefix: new HarmonyMethod(typeof(NoBackend), nameof(ApproveHost)));
        }

        static bool Approve(ConnectionApprovalManager __instance, ConnectionApproval connectionApproval)
        {
            if (Call(__instance, "GetConnectionRejectionCode", connectionApproval) != null) return true;
            Call(__instance, "ApproveConnection", connectionApproval.ClientID, Player(connectionApproval.ConnectionData.SteamId));
            return false;
        }

        static bool ApproveHost(ConnectionApprovalManager __instance)
        {
            var host = (ConnectionApproval)Call(__instance, "GetConnectionApprovalByClientId", 0UL);
            AccessTools.Property(typeof(ConnectionData), "JoinTicket").SetValue(host.ConnectionData, "headless");   // the backend would send one
            return Approve(__instance, host);
        }

        static object Call(object on, string method, params object[] args) => AccessTools.Method(on.GetType(), method).Invoke(on, args);

        /// <summary>A server loads its level only once the backend has accepted it.</summary>
        public static void AcceptServer() => AccessTools.Method(typeof(BackendManager), "SetServerState")
            .Invoke(null, new object[] { new ServerState { AuthenticationPhase = AuthenticationPhase.Authenticated } });

        public static byte[] Connection(string steamId) => Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new ConnectionData
        {
            SteamId = steamId, JoinTicket = "headless", EnabledModIds = new string[0], Handedness = PlayerHandedness.Right,
        }));
    }

    /// <summary>
    /// Headless two-process check of server support (tools/check-server.sh): a dedicated server and a second game
    /// that joins it as a client, both running the mod, talking over real NGO named messages on localhost.
    ///   PUCKCONTROL_NETTEST=server   approves the test client without the Puck backend, puts it on the ice,
    ///                                plays its drill for it, then flips the game out of warmup and back.
    ///   PUCKCONTROL_NETTEST=client   PUCKCONTROL_NETTEST_PORT=n: joins the test server and
    ///                                plays through the client side: hello, menu start, markers, records, warmup gate.
    /// Each side logs "[PuckControl][NetTest] PASS" or "FAIL (n)" and quits.
    /// </summary>
    internal sealed class NetTest : MonoBehaviour
    {
        static string role;
        int failures;
        readonly StringBuilder log = new StringBuilder();

        void Awake()
        {
            role = System.Environment.GetEnvironmentVariable("PUCKCONTROL_NETTEST");
            Controls.Greeted = true;
            var h = new Harmony("fyi.mnpl.puckcontrol.nettest");
            if (role == "server")
            {
                StartGate.AutoStartAfter = 1f;
                NoBackend.Patch(h);
                StartCoroutine(Server());
            }
            else
            {
                StartCoroutine(Client());
            }
        }

        void Check(bool ok, string what)
        {
            if (!ok) failures++;
            Line((ok ? "ok   " : "FAIL ") + what);
        }

        void Line(string s) { log.AppendLine("  " + s); Debug.Log("[PuckControl][NetTest] " + s); }

        void Finish()
        {
            string verdict = failures == 0 ? "PASS" : $"FAIL ({failures})";
            Debug.Log($"[PuckControl][NetTest] {role} report\n{log}");
            Debug.Log("[PuckControl][NetTest] " + verdict);
            StartCoroutine(Quit());
        }

        IEnumerator Quit() { yield return new WaitForSecondsRealtime(1.5f); Application.Quit(failures == 0 ? 0 : 1); }

        static IEnumerator Until(System.Func<bool> cond, float seconds)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t0 < seconds) yield return null;
        }

        // ---------- server ----------

        IEnumerator Server()
        {
            Player p = null;
            yield return Until(() =>
            {
                p = PlayerRegistry.GetPlayers().FirstOrDefault(x => x.OwnerClientId > 0 && !x.IsBot);
                return p;
            }, 180f);
            Check(p, "a client joined");
            if (!p) { Finish(); yield break; }
            ulong cid = p.OwnerClientId;
            Line($"client {cid} joined");

            // on the ice like a bot: blue team, a free skater position
            var pos = FindObjectsByType<PlayerPosition>(FindObjectsSortMode.None).FirstOrDefault(x => !x.IsClaimed && x.Team == PlayerTeam.Blue && x.Role != PlayerRole.Goalie);
            p.Server_SetGameState(null, PlayerTeam.Blue);
            if (pos) pos.Server_Claim(p);
            yield return Until(() => p && p.PlayerBody && p.Stick, 30f);
            Check(p && p.PlayerBody, "client player has a body");

            yield return Until(() => Net.HasMod(cid), 30f);
            Check(Net.HasMod(cid), "client said hello (has the mod)");

            Session s = null;
            yield return Until(() => (s = Sessions.Get(p, false)) != null && s.Drills.State == RunState.Running, 60f);
            Check(s != null && s.Drills.State == RunState.Running, "client's start request made a running drill on the server");
            if (s != null && s.Drills.State == RunState.Running) yield return Carry(s);
            yield return Until(() => s == null || s.Drills.State == RunState.Result, 10f);
            Check(s != null && s.Drills.LastSuccess, $"server judged the client's rep a clear ({s?.Drills.LastReason})");
            Check(!File.Exists(Path.GetFullPath("PuckControl_records.json")), "server wrote no records file (records live on the client)");

            // vanilla player: a /pc command gets the Workshop pointer, no session
            bool ours = Sessions.OnCommand(987654, "/pc", new[] { "1" });
            Check(ours, "/pc from a client without the mod is answered");

            // the game starts: training stops, the client is told; then back to warmup
            yield return new WaitForSecondsRealtime(3f);
            var gm = Game.The<GameManager>();
            gm.Server_SetGameState(GamePhase.Play);
            yield return Until(() => s.Active == null, 5f);
            Check(s.Active == null, "leaving warmup stopped the client's training");
            yield return new WaitForSecondsRealtime(3f);
            gm.Server_SetGameState(GamePhase.Warmup);

            yield return Until(() => s.Shooting.State != RunState.Idle, 30f);
            Check(s.Shooting.State != RunState.Idle, "client started shooting after warmup came back");
            yield return Until(() => s.Drills.Drill?.Course?.IsDrill == true && s.Drills.State == RunState.Running, 45f);
            Check(s.Drills.Drill?.Course?.IsDrill == true, "custom drill reached the server");
            if (s.Drills.Drill?.Course?.IsDrill == true && s.Drills.CurrentPuck)
            {
                Runner.TestStickTouching = true;
                var b = s.Drills.CurrentPuck.Rigidbody;
                b.position = b.transform.position = CourseRules.MakeFrame().P(0, 5) + Vector3.up * 0.05f;
                yield return Until(() => s.Drills.State == RunState.Result, 2f);
                Runner.TestStickTouching = false;
            }
            yield return Until(() => !p, 60f);   // the client quits when it's done
            yield return null; yield return null;
            Check(!Sessions.All.Any(), "session removed when the client left");
            Finish();
        }

        /// <summary>Carry the client's puck through its gates and into the net, body alongside (as the self-test does).</summary>
        IEnumerator Carry(Session s)
        {
            var run = s.Drills; var l = run.Layout; var net = run.Net; var puck = run.CurrentPuck; var body = s.Player.PlayerBody;
            var path = new List<Vector3> { puck.transform.position };
            foreach (var g in l.Gates) path.Add(g.Ideal);
            if (l.FinishInNet) { path.Add(net.Mouth - net.Out * 1.5f); path.Add(net.Mouth + net.Out * 0.3f); }
            else path.Add(path[path.Count - 1] + l.Facing);
            Vector3 off = body.transform.position - puck.transform.position;
            float y = puck.transform.position.y;
            for (int i = 1; i < path.Count && run.State == RunState.Running; i++)
            {
                Vector3 a = path[i - 1], b = path[i];
                float len = Pack.Flat(b - a).magnitude, done = 0f;
                while (done < len && run.State == RunState.Running)
                {
                    yield return new WaitForFixedUpdate();
                    done = Mathf.Min(len, done + 6f * Time.fixedDeltaTime);
                    Vector3 q = Vector3.Lerp(a, b, done / Mathf.Max(0.001f, len)); q.y = y;
                    puck.Rigidbody.position = q; puck.transform.position = q; puck.Rigidbody.linearVelocity = Vector3.zero;
                    body.Server_Teleport(q + off, body.transform.rotation);
                }
            }
        }

        // ---------- client ----------

        IEnumerator Client()
        {
            ushort port = ushort.Parse(System.Environment.GetEnvironmentVariable("PUCKCONTROL_NETTEST_PORT") ?? "30609");
            var nm = NetworkManager.Singleton;
            yield return Until(() => nm = NetworkManager.Singleton, 120f);
            yield return new WaitForSecondsRealtime(5f);

            nm.NetworkConfig.ConnectionData = NoBackend.Connection("76561190000004242");
            nm.GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", port);
            Check(nm.StartClient(), "StartClient");
            yield return Until(() => nm.IsConnectedClient, 60f);
            Check(nm.IsConnectedClient, $"connected to 127.0.0.1:{port}");
            if (!nm.IsConnectedClient) { Finish(); yield break; }

            yield return Until(() => View.Available, 20f);
            Check(View.Available, "server answered hello over the network");
            Check(View.ServerVersion == Pack.Version, $"server version {View.ServerVersion}");
            Check(View.Allowed, $"training open in warmup ({View.WhyNot})");

            Player me = null;
            yield return Until(() => (me = Runner.LocalPlayer()) && me.PlayerBody, 40f);
            Check(me && me.PlayerBody, "on the ice");

            int push = Pack.IndexOf("push");
            Check(Modes.Start(Mode.Drills, push, out var err), "start request sent " + err);
            yield return Until(() => View.Drills.State != RunState.Idle, 10f);
            Check(View.Drills.State != RunState.Idle && View.Drills.DrillIndex == push, $"state arrived: drill {View.Drills.DrillIndex} {View.Drills.State}");
            var root = GameObject.Find("PuckControl_Drill");
            Check(root && Markers.Parts >= 2, $"drill markers built on the client ({Markers.Parts})");
            Check(View.Drills.Layout != null && View.Drills.Net != null, "client rebuilt the layout from drill + net");

            yield return Until(() => Store.Get("push").Clears >= 1, 40f);
            Check(Store.Get("push").Clears >= 1 && Store.Get("push").Medal != Medal.None, $"clear recorded on the client ({Store.Get("push").Medal} {Store.Get("push").Best:0.0}s)");
            Check(File.Exists(Path.GetFullPath("PuckControl_records.json")), "client wrote its records file");
            Check(Store.Get("push").Attempts >= 1, "attempt counted on the client");
            var ghost = Ghosts.Get("push");
            Check(ghost != null && ghost.Count >= 5 && ghost.Splits.Count == View.Drills.Layout.Gates.Count,
                  $"client recorded a ghost of the clear ({ghost?.Count ?? 0} samples, {ghost?.Splits.Count ?? 0} splits)");

            yield return Until(() => !View.Allowed, 30f);
            Check(!View.Allowed, "told training closed when the game left warmup");
            yield return Until(() => View.Active == null, 5f);
            Check(View.Active == null && !GameObject.Find("PuckControl_Drill"), "markers gone after training stopped");
            Check(!Modes.Start(Mode.Drills, push, out err) && (err ?? "").Contains("warmup"), $"start refused out of warmup: '{err}'");

            yield return Until(() => View.Allowed, 30f);
            Check(View.Allowed, "told training reopened in warmup");
            Modes.Start(Mode.Shooting, 0, out _);
            yield return Until(() => View.Shooting.Setup != null, 10f);
            Check(View.Shooting.Setup != null && GameObject.Find("PuckControl_Shot"), "shooting state + markers on the client");
            Modes.ToggleExample();
            yield return Until(() => View.Shooting.ExampleOn, 5f);
            Check(View.Shooting.ExampleOn, "H request reached the server and came back");

            Check(Modes.Start(Mode.FreeSkate, 0, out err), "free skate request sent " + err);
            yield return Until(() => View.Free.Active, 10f);
            Check(View.Free.Active && GameObject.Find("PuckControl_FreeSkate"), "free skate state + spot marker on the client");
            Vector3 before = View.Free.Spot;
            Modes.Act("spot");
            yield return Until(() => View.Free.Spot != before, 5f);
            Check(View.Free.Spot != before, $"B moved the reset spot ({before} -> {View.Free.Spot})");

            Modes.Stop();
            yield return Until(() => View.Active == null, 5f);
            Check(View.Active == null && !GameObject.Find("PuckControl_FreeSkate"), "stop request");

            // a course big enough to travel in fragments, there and back: it mustn't lose to the small messages around it
            var big = new Course { Name = "Big" };
            big.Items.Add(new Item("start", -20f, 0f)); big.Items.Add(new Item("goal", 0f, 0f));
            CourseRules.SnapToNet(big.Items[1]);
            big.Items.AddRange(new[] { new Item("tire", -8, 5), new Item("deke", -4, 5, 60), new Item("rebound", 0, 5, 15) });
            big.Items.Add(new Item("wall", 20, 10) { Length = 7.25f });
            big.Items.Add(new Item("man", 10, -10) { Ai = Minds.Patrol, Pace = 1.5f, Range = 2f });
            var rnd = new System.Random(1);
            for (int i = 0; i < 240; i++) big.Items.Add(new Item("cone", rnd.Next(-3000, 3000) / 100f, rnd.Next(-1500, 1500) / 100f, rnd.Next(24) * 15));
            Check(View.StartCourse(big, null, out err), $"course request sent ({big.ToCode().Length} characters) {err}");
            yield return Until(() => View.Placed != null && View.Drills.State == RunState.Running, 15f);
            Check(View.Placed?.Key == big.Key && View.Drills.Drill?.Course != null && View.Drills.Layout != null, $"course on the ice on the client ({View.Placed?.Items.Count} pieces, {View.Drills.State})");
            big.Gold = 44; big.Silver = 60;
            Check(View.StartCourse(big, null, out err), $"revised targets sent {err}");
            yield return Until(() => View.Drills.Drill?.Gold == 44, 5f);
            Check(View.Drills.Drill?.Gold == 44 && View.Drills.Drill?.Silver == 60, "same layout, revised medal targets");
            Modes.Stop();
            yield return Until(() => View.Placed == null, 10f);
            Check(View.Placed == null && !GameObject.Find("PuckControl_Course"), "course gone after stopping");

            var stages = Course.NewDrill("Two stages");
            stages.Items.AddRange(new[] { new Item("start", 0, 0), new Item("finish", 4, 0) });
            stages.Shots.Add(Samples.GiveAndGo());
            Check(View.StartCourse(stages, null, out err), $"drill request sent {err}");
            yield return Until(() => View.Drills.Drill?.Course?.StageIndex == 1 && View.Placed?.StageIndex == 1, 12f);
            Check(View.Placed?.Key == stages.Key && View.Drills.Layout?.Gates.FirstOrDefault()?.ReturnSpeed == 12f &&
                View.Drills.Drill?.Tip == stages.Shots[1].Cue && Store.Get(stages.Key).Clears == 0, "client switched stages without a premature record");
            Modes.Stop();
            yield return Until(() => View.Placed == null, 5f);

            // a shot pack: the pieces on the ice change with every shot, so each side has to be on the same one
            var pack = Samples.Pack();
            Check(View.StartCourse(pack, null, out err), $"shot pack request sent {err}");
            for (int n = 0; n < 2; n++)
            {
                if (n > 0) View.Request("next");
                yield return Until(() => View.Shooting.Pack != null && View.Shooting.PackShot == n && View.Shooting.Setup != null && View.Placed != null && View.Placed.Items.Count == pack.Shots[n].Items.Count, 10f);
                Check(View.Shooting.Pack?.Key == pack.Key && View.Shooting.PackShot == n && View.Placed?.Items.Count == pack.Shots[n].Items.Count, $"pack shot {n + 1}: client on {View.Shooting.PackShot + 1} with {View.Placed?.Items.Count} pieces, {View.Shooting.State}");
            }
            View.Request("example");
            yield return Until(() => View.Shooting.Repeating, 5f);
            Check(View.Shooting.Repeating && View.Shooting.PackShot == 1, "repeat kept shot 2");
            View.Request("next");
            yield return Until(() => View.Shooting.PackShot == 2, 5f);
            Check(View.Shooting.Repeating && View.Shooting.PackShot == 2 && View.Shooting.ShotNo == 1, "practice next without a miss");
            View.Request("example");
            yield return Until(() => !View.Shooting.Repeating, 5f);
            Check(!View.Shooting.Repeating && View.Shooting.PackShot == 0 && View.Shooting.ShotNo == 0, "fresh scored pack after repeat");
            Modes.Stop();
            yield return Until(() => View.Active == null && View.Placed == null, 10f);
            Check(View.Placed == null, "pack gone after stopping");
            Finish();
        }
    }
}
