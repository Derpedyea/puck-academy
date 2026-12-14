// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace PuckControl
{
    /// <summary>
    /// Headless check of the practice latency (the game's own since B1572) the Ping tab sets (PUCKCONTROL_LAGTEST=1, game in -batchmode, run by tools/check-all.sh).
    /// The checks run a server with no skater of its own, so this restarts it as a host (like Practice),
    /// puts the host's own skater on the ice and drives its inputs (ClientValue, what the keyboard would set). For each
    /// simulated ping it measures how long a key press takes to reach the server's input (ServerValue) and to move the
    /// skater, and that the live inputs (and so the camera) are never left holding the delayed values.
    /// Logs "[PuckControl][LagTest] PASS" or "FAIL (n)" and quits.
    ///
    /// Sim vs a real connection (tools/check-lag-real.sh). "Seen" = key press until your own skater visibly moves on
    /// your screen, the delay a player feels.
    ///   PUCKCONTROL_LAGTEST=seen     host as above; seen with the sim at each of PUCKCONTROL_LAGTEST_SIMS (ms, comma list)
    ///   PUCKCONTROL_LAGTEST=server   dedicated server: approves the client, puts it on the ice, quits when it leaves
    ///   PUCKCONTROL_LAGTEST=client   joins 127.0.0.1:PUCKCONTROL_LAGTEST_PORT (a lag relay in front of the server), seen
    ///   PUCKCONTROL_LAGTEST=practice "Play > Training > Practice" as the game hosts it: the menu opens by itself, a drill
    ///                                starts and the ping setting is allowed
    /// </summary>
    internal sealed class LagTest : MonoBehaviour
    {
        int failures;
        readonly StringBuilder log = new StringBuilder();
        static bool driving;
        static readonly string role = System.Environment.GetEnvironmentVariable("PUCKCONTROL_LAGTEST");

        void Awake()
        {
            Controls.Greeted = role != "practice";
            var h = new Harmony("fyi.mnpl.puckcontrol.lagtest");
            if (role != "client") NoBackend.Patch(h);
            // the test sets the inputs; don't let the (empty) keyboard reset them every frame
            h.Patch(AccessTools.Method(typeof(PlayerInput), "UpdateInputs"), prefix: new HarmonyMethod(typeof(LagTest), nameof(NoKeyboard)));
            StartCoroutine(role == "server" ? Server() : role == "client" ? Client() : role == "practice" ? Practice() : Run());
        }

        static bool NoKeyboard() => !driving;

        void Check(bool ok, string what) { if (!ok) failures++; Line((ok ? "ok   " : "FAIL ") + what); }
        void Line(string s) { log.AppendLine("  " + s); Debug.Log("[PuckControl][LagTest] " + s); }

        static IEnumerator Until(System.Func<bool> cond, float seconds)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t0 < seconds) yield return null;
        }

        static void OnTheIce(Player p)
        {
            var pos = FindObjectsByType<PlayerPosition>(FindObjectsSortMode.None).FirstOrDefault(x => !x.IsClaimed && x.Team == PlayerTeam.Blue && x.Role != PlayerRole.Goalie);
            p.Server_SetGameState(null, PlayerTeam.Blue);
            if (pos) pos.Server_Claim(p);
        }

        /// <summary>Restart the batchmode server as a host and put the host's own skater on the ice.</summary>
        IEnumerator HostWithSkater(System.Action<Player> done)
        {
            var nm = NetworkManager.Singleton;
            yield return Until(() => (nm = NetworkManager.Singleton) && ServerReadinessManager.IsOpen, 120f);
            yield return new WaitForSecondsRealtime(2f);
            Line("dedicated server up; restarting as a host");
            nm.Shutdown();
            yield return Until(() => !nm.IsListening && !nm.ShutdownInProgress, 20f);
            yield return new WaitForSecondsRealtime(1f);
            nm.NetworkConfig.ConnectionData = NoBackend.Connection("76561190000000707");
            Check(nm.StartHost(), "StartHost");
            // the server loads its level once the backend has vouched for it; stand in for the backend (test only)
            yield return new WaitForSecondsRealtime(0.5f);
            NoBackend.AcceptServer();

            Player p = null;
            yield return Until(() =>
            {
                p = PlayerRegistry.GetPlayers().FirstOrDefault(x => x && x.IsLocalPlayer);
                return p;
            }, 60f);
            Check(p, "host has its own player");
            if (!p) yield break;
            OnTheIce(p);
            yield return Until(() => p && p.PlayerBody && p.Stick && p.PlayerInput, 30f);
            Check(p && p.PlayerBody && p.PlayerInput, "host skater on the ice");
            if (!p || !p.PlayerBody) yield break;
            // the game only simulates lag in its practice mode; this server runs the default one
            AccessTools.Field(typeof(GlobalStateManager), "gameModeClientConfig").SetValue(null, new GameModeClientConfig { AllowSimulatedLatency = true });
            driving = true;
            yield return new WaitForSecondsRealtime(2f);
            done(p);
        }

        IEnumerator Practice()
        {
            NoBackend.PatchServer();
            StartGate.AutoStartAfter = 1.6f;   // a rep starts when you move; nobody moves here
            yield return Until(() => Game.The<ServerManager>() && Game.The<ServerManager>().UnityTransport, 60f);
            yield return new WaitForSecondsRealtime(3f);   // the game opens the locker room first
            if (UnityEngine.InputSystem.Keyboard.current == null) UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            NoBackend.SignIn("76561190000000707");
            EventManager.Trigger(new PracticeHostRequested());   // what the Practice button does
            Player p = null;
            yield return Until(() => p = PlayerRegistry.GetPlayers().FirstOrDefault(x => x && x.IsLocalPlayer), 60f);
            Check(p && Game.The<ServerManager>().ServerConfig.gameMode == "practice", "Practice is up with your player in it");
            if (!p) { Finish(); yield break; }
            OnTheIce(p);
            yield return Until(() => p.PlayerBody && p.Stick, 30f);
            yield return Until(() => Menu.IsOpen, 10f);
            Check(Menu.IsOpen, $"the menu opens by itself (allowed {View.Allowed} {View.WhyNot}, in practice {Controls.InPractice})");
            Menu.PickNumber(1);
            yield return Until(() => View.Drills.State == RunState.Running, 15f);
            Check(!Menu.IsOpen && View.Drills.State == RunState.Running, $"drill 1 starts from the menu ({View.Drills.State})");
            var puck = Runner.Instance.CurrentPuck;
            p.Client_RequestPuckRespawnRpc(SettingsManager.PracticePuckSpawnLocation);
            yield return new WaitForSecondsRealtime(0.3f);
            Check(puck && puck.IsSpawned && PuckRegistry.GetPucks().Count == 1, "R leaves only the original drill puck");
            Modes.Stop();
            yield return Until(() => Modes.Active == null, 2f);
            Check(PuckRegistry.GetPucks().Count == 0, "stopping the drill clears the ice");
            p.Client_RequestPuckRespawnRpc(SettingsManager.PracticePuckSpawnLocation);
            yield return new WaitForSecondsRealtime(0.3f);
            Check(PuckRegistry.GetPucks().Count == 1, "R spawns a puck again after stopping training");
            Lag.Set(100);
            yield return new WaitForSecondsRealtime(1f);
            Check(Lag.Active, "the ping setting works here");
            Finish();
        }

        IEnumerator Run()
        {
            Player p = null;
            yield return HostWithSkater(x => p = x);
            if (!p) { Finish(); yield break; }
            if (role == "seen")
            {
                foreach (var v in (System.Environment.GetEnvironmentVariable("PUCKCONTROL_LAGTEST_SIMS") ?? "0,100").Split(','))
                {
                    Lag.Set(int.Parse(v));
                    yield return Seen(p, $"host, sim {v} ms");
                }
                driving = false;
                Finish();
                yield break;
            }

            float base0 = -1f;
            foreach (int ms in new[] { 0, 150, 60, 250 })
            {
                yield return Press(p, ms, (server, move, restored, active) =>
                {
                    Line($"ping {ms,3} ms: key -> server input {server * 1000f,4:0} ms, -> skater moving {move * 1000f,4:0} ms");
                    if (ms == 0) { base0 = server; Check(server >= 0f && server < 0.05f, $"no sim: input reaches the server at once ({server * 1000f:0} ms)"); Check(!active, "no sim: Lag.Active is off"); }
                    else
                    {
                        float extra = server - Mathf.Max(0f, base0);
                        Check(server >= 0f && Mathf.Abs(extra - ms / 1000f) < 0.04f, $"{ms} ms sim: input arrives {extra * 1000f:0} ms later than with no sim");
                        Check(active, $"{ms} ms sim: Lag.Active");
                    }
                    Check(move >= server && move - server < 0.3f, $"{ms} ms: skater starts moving after the input lands ({(move - server) * 1000f:0} ms)");
                    Check(restored, $"{ms} ms: live input kept between sends (not left on the delayed value)");
                });
            }

            // the stick: aim input is delayed the same way
            Lag.Set(120);
            var inp = p.PlayerInput;
            yield return new WaitForSecondsRealtime(0.5f);
            var from = inp.StickRaycastOriginAngleInput.ClientValue;
            var to = from + new Vector2(10f, from.y > 0f ? -30f : 30f);   // inward: the aim is clamped at the edges
            float t0 = Time.realtimeSinceStartup;
            inp.StickRaycastOriginAngleInput.ClientValue = to;
            yield return Until(() => Vector2.Distance(inp.StickRaycastOriginAngleInput.ServerValue, to) < 1f, 2f);
            float stick = Time.realtimeSinceStartup - t0;
            Line($"stick aim at 120 ms: {stick * 1000f:0} ms");
            Check(Mathf.Abs(stick - 0.12f) < 0.05f, $"stick aim delayed by the sim ({stick * 1000f:0} ms)");

            driving = false;
            Finish();
        }

        /// <summary>Stand still, then hold forward: time to ServerValue and to the body moving.</summary>
        IEnumerator Press(Player p, int ms, System.Action<float, float, bool, bool> report)
        {
            var inp = p.PlayerInput;
            Lag.Set(ms);
            inp.MoveInput.ClientValue = Vector2.zero;
            inp.StopInput.ClientValue = true;
            yield return Until(() => inp.MoveInput.ServerValue.sqrMagnitude < 0.01f && p.PlayerBody.Rigidbody.linearVelocity.magnitude < 0.1f, 6f);
            inp.StopInput.ClientValue = false;
            yield return new WaitForSecondsRealtime(0.5f);
            float t0 = Time.realtimeSinceStartup;
            inp.MoveInput.ClientValue = new Vector2(0f, 1f);
            bool restored = true;
            float server = -1f, move = -1f;
            while (Time.realtimeSinceStartup - t0 < 2f && (server < 0f || move < 0f))
            {
                yield return null;
                if (inp.MoveInput.ClientValue.y < 0.5f) restored = false;
                float t = Time.realtimeSinceStartup - t0;
                if (server < 0f && inp.MoveInput.ServerValue.y > 0.5f) server = t;
                if (move < 0f && p.PlayerBody.Rigidbody.linearVelocity.magnitude > 0.3f) move = t;
            }
            report(server, move, restored, Lag.Active);
            inp.MoveInput.ClientValue = Vector2.zero;
        }

        /// <summary>Key press until the skater's drawn position has moved 5 cm, as the player sees it. Alternates
        /// forward / back so the skater stays put. Same steps on a host and a client, so the two compare directly.</summary>
        IEnumerator Seen(Player p, string label, int reps = 10)
        {
            var inp = p.PlayerInput;
            var tr = p.PlayerBody.transform;
            var got = new List<float>();
            for (int i = 0; i < reps; i++)
            {
                inp.MoveInput.ClientValue = Vector2.zero;
                inp.StopInput.ClientValue = true;
                Vector3 last = tr.position;
                float still = 0f, w0 = Time.realtimeSinceStartup;
                while (still < 0.4f && Time.realtimeSinceStartup - w0 < 8f)
                {
                    yield return null;
                    still = (tr.position - last).magnitude < 0.0005f ? still + Time.unscaledDeltaTime : 0f;
                    last = tr.position;
                }
                inp.StopInput.ClientValue = false;
                yield return new WaitForSecondsRealtime(0.4f + Random.value * 0.2f);   // so presses don't line up with ticks
                Vector3 from = tr.position;
                float t0 = Time.realtimeSinceStartup, t = -1f;
                inp.MoveInput.ClientValue = new Vector2(0f, i % 2 == 0 ? 1f : -1f);
                while (Time.realtimeSinceStartup - t0 < 3f)
                {
                    yield return null;
                    var d = tr.position - from; d.y = 0f;
                    if (d.magnitude > 0.05f) { t = Time.realtimeSinceStartup - t0; break; }
                }
                got.Add(t);
            }
            inp.MoveInput.ClientValue = Vector2.zero;
            var ok = got.Where(x => x >= 0f).OrderBy(x => x).ToList();
            float med = ok.Count > 0 ? ok[ok.Count / 2] : -1f;
            Line($"seen {label}: median {med * 1000f:0} ms  [{string.Join(" ", got.Select(x => (x * 1000f).ToString("0")))}]");
            Check(ok.Count == reps, $"seen {label}: every press moved the skater");
        }

        // ---------- sim vs real: dedicated server + client ----------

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
            OnTheIce(p);
            yield return Until(() => !p, 300f);   // the client quits when it's done
            Finish();
        }

        IEnumerator Client()
        {
            ushort port = ushort.Parse(System.Environment.GetEnvironmentVariable("PUCKCONTROL_LAGTEST_PORT") ?? "30609");
            string label = System.Environment.GetEnvironmentVariable("PUCKCONTROL_LAGTEST_LABEL") ?? "client";
            var nm = NetworkManager.Singleton;
            yield return Until(() => nm = NetworkManager.Singleton, 120f);
            yield return new WaitForSecondsRealtime(5f);
            nm.NetworkConfig.ConnectionData = NoBackend.Connection("76561190000004343");
            nm.GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", port);
            Check(nm.StartClient(), "StartClient");
            yield return Until(() => nm.IsConnectedClient, 60f);
            Check(nm.IsConnectedClient, $"connected to 127.0.0.1:{port}");
            Player me = null;
            yield return Until(() => (me = Runner.LocalPlayer()) && me.PlayerBody && me.PlayerInput, 40f);
            Check(me && me.PlayerBody, "on the ice");
            if (!me || !me.PlayerBody) { Finish(); yield break; }
            driving = true;
            yield return new WaitForSecondsRealtime(3f);
            Line($"client ping as the game sees it: {me.Ping} ms");
            yield return Seen(me, label);
            driving = false;
            Finish();
        }

        void Finish()
        {
            string verdict = failures == 0 ? "PASS" : $"FAIL ({failures})";
            Debug.Log($"[PuckControl][LagTest] report\n{log}");
            Debug.Log("[PuckControl][LagTest] " + verdict);
            StartCoroutine(Quit());
        }

        IEnumerator Quit() { yield return new WaitForSecondsRealtime(1.5f); Application.Quit(failures == 0 ? 0 : 1); }
    }
}
