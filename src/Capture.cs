// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckControl
{
    /// <summary>
    /// Workshop screenshots, headless (PUCKCONTROL_CAPTURE=&lt;dir&gt;, game in -batchmode WITHOUT -nographics).
    /// A bot really plays each drill: the real runner judges it, its stick is aimed at the puck, the mod's own HUD
    /// renders into a texture and is laid over a camera render of the rink. Writes PNGs and quits.
    /// </summary>
    internal sealed partial class Capture : MonoBehaviour
    {
        /// <summary>PUCKCONTROL_CAPTURE_SCALE=2 renders at 3840x2160 (Steam asks for 1080p or more; 4K survives zooming in).</summary>
        static readonly int Scale = int.TryParse(System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_SCALE"), out var sc) && sc > 1 ? sc : 1;
        static readonly int W = 1920 * Scale, H = 1080 * Scale;
        string outDir;
        RenderTexture sceneRT, uiRT;
        Camera cam;
        Player bot;
        float reach = 2.5f;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE");
            Ping.Mask = true;   // shots go on the Workshop page: never show the real pings
            StartGate.AutoStartAfter = 1.6f;   // scripted bot: start like the old countdown
            Directory.CreateDirectory(outDir);
            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            Debug.Log($"[PuckControl][Capture] graphics device {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName}");
            float deadline = Time.realtimeSinceStartup + 120f;
            while (!(ServerReadinessManager.IsOpen && Rink.Ensure()) && Time.realtimeSinceStartup < deadline) yield return new WaitForSecondsRealtime(0.5f);
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) { Quit("no graphics device (run without -nographics)"); yield break; }

            BotManager.Server_SpawnBots(1, PlayerTeam.Blue);
            for (float t = 0; t < 20f && (!bot || !bot.PlayerBody || !bot.Stick); t += 0.5f)
            {
                foreach (var p in PlayerRegistry.GetPlayers())
                    if (p.IsBot) bot = p;
                yield return new WaitForSecondsRealtime(0.5f);
            }
            if (!bot || !bot.PlayerBody) { Quit("bot didn't spawn"); yield break; }
            var brain = bot.GetComponent<BotInputDriver>();
            if (brain) Destroy(brain);
            // its last inputs stay held after the brain goes (seen: W + turn, so it skated off by itself)
            bot.PlayerInput.MoveInput.ServerValue = Vector2.zero;
            bot.PlayerInput.SprintInput.ServerValue = false;
            var reachField = HarmonyLib.AccessTools.Field(typeof(StickPositioner), "maximumReach");
            if (reachField != null && bot.StickPositioner) reach = (float)reachField.GetValue(bot.StickPositioner);
            Runner.TestPlayer = bot;

            SetUpRendering();
            var run = Runner.Instance;
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "shoot") { yield return ShootingShots(run); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "net") { yield return NetShots(run); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "thumbs") { yield return Thumbs(run); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "menu") { yield return MenuShots(run); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "ghost") { yield return GhostShots(run); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "ping") { yield return PingShots(run); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "pieces") { yield return PieceShots(); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "course") { yield return CourseShots(run); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "typing") { yield return TypingChecks(); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "drill") { yield return DrillShots(run); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "edit") { yield return EditShots(run); Quit("done"); yield break; }
            if (System.Environment.GetEnvironmentVariable("PUCKCONTROL_CAPTURE_ONLY") == "goalie") { yield return GoalieShots(run); Quit("done"); yield break; }
            Controls.Greeted = true;   // keep the join hint off the gallery shots

            // 1. Snake, mid-weave, what the player sees
            yield return Play(run, "snake", 2, 0.35f);
            yield return Shot("snake", PlayerView(run, 1.0f, 1.9f), true);
            // 1b. Hero for the square Workshop icon: blade and puck high in frame, cones and gate beyond
            yield return Shot("hero", PlayerView(run, 0.5f, 1.95f), true, hideBody: true, noHud: true);
            yield return Shot("hero3p", OverShoulder(run), noHud: true);
            // 2. Figure 8: angled view across both loops
            yield return Play(run, "eight", 3, 0.5f);
            yield return Shot("eight", Rel(run, Mid(run.Layout.Cones[0], run.Layout.Cones[1]), -8f, 3f, 5.5f, 1f));
            // 3. Stickhandle lane with a running dribble count
            Runner.TestStickTouching = true;
            yield return PlayDribbling(run, 0.5f);
            yield return Shot("hands", PlayerView(run, 1.2f, 1.9f), true);
            Runner.TestStickTouching = false;
            // 4. Left turns around the cone
            yield return Play(run, "left", 2, 0.6f);
            yield return Shot("left", Rel(run, run.Layout.Cones[0], -7f, -4f, 5f));
            // 5. Behind the net
            yield return Play(run, "behind", 1, 0.6f);
            yield return Shot("behind", Rel(run, run.Net.Mouth, -7f, 5f, 4.2f));
            // 6. A real clear: the result banner over the net
            yield return Play(run, "push", -1, 1f);
            for (float t = 0; t < 1.5f && run.State != RunState.Result; t += Time.deltaTime) yield return null;
            // What you see right after scoring: from the slot, puck in the net, result banner. Bot hidden.
            Vector3 slot = run.Net.Mouth - run.Net.Out * 6f + Vector3.up * 1.75f;
            yield return Shot("result", (slot, run.Net.Mouth + Vector3.up * 0.5f), firstPerson: true, hideBot: true);
            // 7. Drill list (F6) over centre ice, records from the game folder's records file
            run.Stop();
            Menu.Open();
            yield return Shot("menu", Rel(run, Rink.Center, -10f, 0f, 1.8f, 16f));
            Menu.Close();
            Quit("done");
        }

        /// <summary>Menu tile images (assets/thumbs): every drill waiting on its spot, every shot with its example
        /// running. A high three-quarter view from behind the start that fits the whole layout.</summary>
        /// <summary>The ghost has its puck off the stick and on the way to the net: the moment that explains the example.</summary>
        static bool DemoShooting => Markers.DemoPhase > 0.6f && Markers.DemoPhase < 0.7f;

        IEnumerator Thumbs(Runner run)
        {
            StartGate.AutoStartAfter = 999f;   // stay on the spot
            foreach (var d in Pack.Drills)
            {
                run.Begin(Pack.IndexOf(d.Id), out _);
                for (float t = 0; t < 1.2f; t += Time.deltaTime) { AimStick(run.CurrentPuck); yield return null; }
                var l = run.Layout;
                yield return Shot("thumb-" + d.Id, Behind(l.Start, l.Facing, 7f), noHud: true);
            }
            run.Stop();
            var sh = Shooter.Instance;
            foreach (var shot in Shots.All)
            {
                if (shot.Build == null) continue;
                sh.Begin(Shots.IndexOf(shot.Id), out _);
                if (!sh.ExampleOn) sh.ToggleExample();
                for (float t = 0; t < 1.2f || !DemoShooting; t += Time.deltaTime) { AimStick(sh.CurrentPuck); yield return null; }
                var cam = InsideRink(ShotCam(sh));
                yield return Shot("thumb-shot_" + shot.Id, cam, noHud: true, hideBot: true, before: () => Markers.FadeDemo(cam.pos));
            }
            sh.Stop();
            // free skate: skater at centre ice with a puck on the stick, nets far off
            Modes.Start(Mode.FreeSkate, 0, out _);
            var fs = FreeSkate.Instance;
            fs.Reset();
            for (float t = 0; t < 1.4f; t += Time.deltaTime) { AimStick(fs.CurrentPuck); yield return null; }
            Transform b = bot.PlayerBody.transform;
            yield return Shot("thumb-freeskate", Behind(b.position, Pack.Flat(b.forward).normalized, 7f), noHud: true);
            fs.Stop();
        }

        static (Vector3 pos, Vector3 look) InsideRink((Vector3 pos, Vector3 look) v)
        {
            v.pos.x = Mathf.Clamp(v.pos.x, Rink.Center.x - Rink.HalfX + 1.2f, Rink.Center.x + Rink.HalfX - 1.2f);
            v.pos.z = Mathf.Clamp(v.pos.z, Rink.Center.z - Rink.HalfZ + 1.2f, Rink.Center.z + Rink.HalfZ - 1.2f);
            return v;
        }

        /// <summary>Over the skater's shoulder, high: skater low in frame, the course `ahead` metres out in the middle.</summary>
        static (Vector3 pos, Vector3 look) Behind(Vector3 start, Vector3 facing, float ahead)
        {
            Vector3 side = Vector3.Cross(Vector3.up, facing);
            start.y = Rink.IceY;
            return (start - facing * 4.5f + side * 1.6f + Vector3.up * 3.6f, start + facing * ahead);
        }

        /// <summary>The join hint, then the F6 menu: each tab; the cursor shows; a click on a tile lands on it and
        /// starts it; Esc closes; rebinding a key in Options takes a free key and refuses one Puck uses.</summary>
        /// <summary>The PING tab: a real test of every region in the cached list (seed PingRegions in the config; a
        /// batchmode server isn't a player, so the backend won't list regions for it), a click on a region, and the
        /// HUD chip that says the simulation is on.</summary>
        /// <summary>The Free skate tab's AI GOALIE row: click HARD, the server puts goalies in, the row follows; then OFF.</summary>
        IEnumerator GoalieShots(Runner run)
        {
            Controls.Greeted = true;
            var view = Rel(run, Rink.Center, -10f, 0f, 1.8f, 16f);
            for (float t = 0; t < 3f && View.Goalie == null; t += Time.unscaledDeltaTime) yield return null;
            Menu.Tab = MenuTab.FreeSkate;
            Menu.Open();
            yield return Shot("goalie-menu-off", view);
            var ui = Game.The<UIManager>();
            IEnumerator Press(string level)
            {
                var b = Menu.Root?.Q<Button>("Goalie-" + level);
                var picked = b != null ? ui.RootVisualElement.panel.Pick(b.worldBound.center) : null;
                Log($"goalie {level}: button {(b != null)}, a click there lands on it {picked != null && (picked == b || b.Contains(picked))}");
                (HarmonyLib.AccessTools.Field(typeof(Clickable), "clicked")?.GetValue(b?.clickable) as System.Action)?.Invoke();
                for (float t = 0; t < 1.5f; t += Time.unscaledDeltaTime) yield return null;
            }
            yield return Press("hard");
            bool on = View.Goalie == "hard" && Goalies.All.Count > 0;
            Log($"after HARD: menu shows {View.Goalie}, {Goalies.All.Count} goalie(s) in net, status '{Menu.StatusText}' {(on ? "GOALIE PASS" : "GOALIE FAIL")}");
            yield return Shot("goalie-menu-hard", view);
            Menu.Close();
            var g = Goalies.All.Count > 0 ? Goalies.All[0] : null;
            if (g && g.PlayerBody)
            {
                var gp = g.PlayerBody.transform.position;
                var fwd = g.PlayerBody.transform.forward; fwd.y = 0; fwd.Normalize();
                yield return Shot("goalie-net", (gp + fwd * 6f + Vector3.up * 2f, gp + Vector3.up * 0.6f));
            }
            Menu.Open();
            for (int i = 0; i < 5; i++) yield return null;   // let the reopened menu lay out before the pick check
            yield return Press("off");
            bool off = View.Goalie == "off" && Goalies.All.Count == 0;
            Log($"after OFF: menu shows {View.Goalie}, {Goalies.All.Count} in net {(off ? "GOALIE OFF PASS" : "GOALIE OFF FAIL")}");
            Menu.Close();
        }

        IEnumerator PingShots(Runner run)
        {
            Controls.Greeted = true;
            var view = Rel(run, Rink.Center, -10f, 0f, 1.8f, 16f);
            Log($"ping: {Ping.Regions.Count} cached regions");
            Menu.Tab = MenuTab.Ping;
            Menu.Open();
            yield return null;
            bool autoTest = Ping.Testing;
            for (float t = 0; t < 0.6f; t += Time.unscaledDeltaTime) yield return null;
            yield return Shot("ping-testing", view);
            for (float t = 0; t < 30f && Ping.Testing; t += Time.unscaledDeltaTime) yield return null;
            for (int f = 0; f < 3; f++) yield return null;
            int answered = Ping.Regions.Count(r => r.Ms > 0);
            Log($"ping test done {!Ping.Testing}: {answered}/{Ping.Regions.Count} answered - " + string.Join(", ", Ping.Regions.OrderBy(r => r.Ms).Select(r => $"{r.City} {r.Ms}")));
            yield return Shot("ping", view);

            // click the 3rd region (row 0 is NO LAG)
            var ui = Game.The<UIManager>();
            var tile = Menu.Tile(3);
            var picked = tile != null ? ui.RootVisualElement.panel.Pick(tile.worldBound.center) : null;
            bool lands = picked != null && (picked == tile || tile.Contains(picked));
            using (var e = ClickEvent.GetPooled()) { e.target = picked ?? tile; (picked ?? tile)?.SendEvent(e); }
            yield return null;
            var want = Ping.Regions.Where(r => r.Ms > 0).OrderBy(r => r.Ms).ThenBy(r => r.City).Skip(2).FirstOrDefault();
            var c = Store.Config;
            bool chosen = want != null && c.PingRegion == want.Id && Lag.Ms == want.Ms;
            Log($"click lands on row 3 {lands}, picked {c.PingRegion} {Lag.Ms} ms (want {want?.City} {want?.Ms}) {chosen}");
            yield return Shot("ping-picked", view);
            Menu.Close();
            bool saved = File.ReadAllText("PuckControl_config.json").Contains($"\"PingRegion\": \"{c.PingRegion}\"");
            Log($"saved on close {saved}");
            Lag.Set(100);   // the gallery tells one 100 ms story (checks above are done)
            Lag.TestShowChip = true;
            yield return Play(run, "snake", 2, 0.35f);   // mid-drill, what you see, with the ping tag
            yield return Shot("ping-hud", PlayerView(run, 1.0f, 1.9f), true);
            Lag.TestShowChip = false;
            Log(autoTest && answered >= Ping.Regions.Count - 2 && answered > 0 && lands && chosen && saved ? "PING PASS" : "PING FAIL");
        }

        IEnumerator MenuShots(Runner run)
        {
            for (float t = 0; t < 5f && !Controls.Greeted; t += Time.deltaTime) yield return null;
            Log($"join hint shown: {Controls.Greeted}");
            Transform tb = bot.PlayerBody.transform;
            yield return Shot("greet", (tb.position + Vector3.up * 1.75f, tb.position + tb.forward * 10f + Vector3.up * 1.2f), true, hideBody: true);
            var view = Rel(run, Rink.Center, -10f, 0f, 1.8f, 16f);
            // In Practice the menu opens by itself instead of the hint (this server isn't Practice: pretend it is)
            Hud.ClearBanner();
            Controls.Greeted = false; Controls.InPractice = true;
            for (int f = 0; f < 5 && !Menu.IsOpen; f++) yield return null;
            for (int f = 0; f < 2; f++) yield return null;   // the cursor follows on the next frame
            bool autoOpen = Menu.IsOpen && Controls.Greeted && GlobalStateManager.UIState.IsMouseRequired && !Hud.BannerShowing;
            Log($"auto-open in practice: {autoOpen}");
            Menu.Close();
            Controls.InPractice = false;
            // sample records so the medals show (this copy of the game only)
            Store.Get("push").Best = 5.8f; Store.Get("push").Medal = Medal.Gold; Store.Get("push").Clears = 1;
            Store.Get("carry").Best = 8.6f; Store.Get("carry").Medal = Medal.Silver; Store.Get("carry").Clears = 1;
            Store.Get("left").Best = 15.2f; Store.Get("left").Medal = Medal.Bronze; Store.Get("left").Clears = 1;
            Menu.Tab = MenuTab.Shooting;
            Menu.Open();
            yield return new WaitForSecondsRealtime(0.5f);   // the window fades in
            yield return Shot("menu-shoot", view);
            Menu.SetTab(MenuTab.Options);
            yield return Shot("menu-options", view);
            Menu.SetTab(MenuTab.FreeSkate);
            yield return Shot("menu-free", view);
            Menu.SetTab(MenuTab.Drills);
            yield return Shot("menu", view);
            bool mouseOn = GlobalStateManager.UIState.IsMouseRequired;
            var ui = Game.The<UIManager>();
            var tile = Menu.Tile(2);
            var picked = tile != null ? ui.RootVisualElement.panel.Pick(tile.worldBound.center) : null;
            Log($"tile 3 at {tile?.worldBound}, picks {(picked == tile ? "the tile" : picked?.ToString() ?? "nothing")}");
            bool lands = picked != null && (picked == tile || tile.Contains(picked));
            using (var e = ClickEvent.GetPooled()) { e.target = picked ?? tile; (picked ?? tile)?.SendEvent(e); }
            for (int f = 0; f < 3; f++) yield return null;
            bool started = !Menu.IsOpen && run.DrillIndex == 2 && run.State != RunState.Idle;
            bool mouseOff = !GlobalStateManager.UIState.IsMouseRequired;
            Log($"menu: cursor on while open {mouseOn}, click lands on tile 3 {lands}, click started {run.Drill?.Name} {run.State} {started}, cursor off after {mouseOff}");
            run.Stop();
            // Esc (the game's pause action) closes our menu and doesn't open the pause menu on top
            Menu.Open();
            HarmonyLib.AccessTools.Method(typeof(UINavigator), "OnPauseActionPerformed")
                .Invoke(HarmonyLib.AccessTools.Field(typeof(UIManager), "navigator").GetValue(ui), new object[] { default(UnityEngine.InputSystem.InputAction.CallbackContext) });
            yield return null;
            bool escCloses = !Menu.IsOpen && GlobalStateManager.UINavigation.Screen == UIScreen.None && !GlobalStateManager.UIState.IsMouseRequired;
            Log($"esc closes menu {escCloses}");
            // Rebind "retry" (row 2) on a virtual keyboard: W is Puck's, refused; J is free, taken and saved
            Menu.Tab = MenuTab.Options;
            Menu.Open();
            var kb = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            Menu.TestRebind(1);
            Press(kb, UnityEngine.InputSystem.Key.W);
            Menu.PollRebind(kb);
            string refused = Menu.StatusText;
            bool wRefused = Menu.Rebinding && Store.Config.RetryKey == "X";
            Release(kb);
            Press(kb, UnityEngine.InputSystem.Key.J);
            Menu.PollRebind(kb);
            Release(kb);
            bool jTaken = !Menu.Rebinding && Store.Config.RetryKey == "J" && File.ReadAllText("PuckControl_config.json").Contains("\"RetryKey\": \"J\"");
            Log($"rebind: W refused {wRefused} ('{refused}'), J taken + saved {jTaken} ('{Menu.StatusText}')");
            yield return new WaitForSecondsRealtime(0.5f);   // the window fades in
            yield return Shot("menu-rebound", view);
            Menu.Close();
            Store.Config.RetryKey = "X"; Store.SaveConfig();
            UnityEngine.InputSystem.InputSystem.RemoveDevice(kb);
            Log(autoOpen && mouseOn && lands && started && mouseOff && escCloses && wRefused && jTaken ? "MENU PASS" : "MENU FAIL");
            // the one-time rating prompt: shows, NOT NOW closes it and saves that it asked, it never re-arms
            Store.Config.RatingAsked = false;
            Menu.RequestRate(0f);
            Hud.ClearBanner();
            for (int f = 0; f < 3; f++) yield return null;
            bool rateShown = Menu.RateOpen && GlobalStateManager.UIState.IsMouseRequired;
            yield return new WaitForSecondsRealtime(0.5f);   // the window fades in
            yield return Shot("rate", view);
            var later = Menu.Root?.Q<VisualElement>("RateLater");
            // a Button reacts to a real press/release, not a synthetic ClickEvent: run its own click handler
            (HarmonyLib.AccessTools.Field(typeof(Clickable), "clicked")?.GetValue((later as Button)?.clickable) as System.Action)?.Invoke();
            for (int f = 0; f < 3; f++) yield return null;
            Log($"rate after NOT NOW: open {Menu.RateOpen}, asked {Store.Config.RatingAsked}, mouse {GlobalStateManager.UIState.IsMouseRequired}");
            Menu.RequestRate(0f);
            for (int f = 0; f < 3; f++) yield return null;
            bool rateOnce = !Menu.RateOpen && !Menu.RatePending && Store.Config.RatingAsked && !GlobalStateManager.UIState.IsMouseRequired
                            && File.ReadAllText("PuckControl_config.json").Contains("\"RatingAsked\": true");
            Log($"rate prompt: shown {rateShown}, closed + asked once {rateOnce}");
            Log(rateShown && rateOnce ? "RATE PASS" : "RATE FAIL");
            // the restyled drill panel, waiting on the spot
            StartGate.AutoStartAfter = 999f;
            run.Begin(Pack.IndexOf("snake"), out _);
            for (float t = 0; t < 1.2f; t += Time.deltaTime) { AimStick(run.CurrentPuck); yield return null; }
            Hud.ClearBanner();
            yield return Shot("panel", OverShoulder(run));
            run.Stop();
            StartGate.AutoStartAfter = 1.6f;
            // running: just clock, pace and counters
            yield return Play(run, "snake", 2, 0.4f);
            yield return Shot("panel-running", OverShoulder(run));
            run.Stop();
            // shooting, waiting on the spot with the example on
            StartGate.AutoStartAfter = 999f;
            var sh = Shooter.Instance;
            sh.Begin(Shots.IndexOf("sharp"), out _);
            if (!sh.ExampleOn) sh.ToggleExample();
            for (float t = 0; t < 1.2f || !DemoShooting; t += Time.deltaTime) { AimStick(sh.CurrentPuck); yield return null; }
            var shootCam = InsideRink(ShotCam(sh));
            yield return Shot("panel-shoot", shootCam, before: () => Markers.FadeDemo(shootCam.pos));
            sh.ToggleExample(); sh.Stop();
            yield return null;   // the client view hears about the stop on the session's next tick
            StartGate.AutoStartAfter = 1.6f;
            // free skate from its tab's START button: menu closes, the practice keys show along the bottom
            Menu.Tab = MenuTab.FreeSkate;
            Menu.Open();
            var startBtn = Menu.Root?.Q<Button>("FreeSkateStart");
            (HarmonyLib.AccessTools.Field(typeof(Clickable), "clicked")?.GetValue(startBtn?.clickable) as System.Action)?.Invoke();
            var fs = FreeSkate.Instance;
            for (float t = 0; t < 1f; t += Time.deltaTime) { AimStick(fs.CurrentPuck); yield return null; }
            bool freeOn = !Menu.IsOpen && fs.Active && fs.CurrentPuck;
            Log($"free skate from the menu: {(freeOn ? "FREE PASS" : "FREE FAIL")} (menu open {Menu.IsOpen}, active {fs.Active}, puck {(bool)fs.CurrentPuck})");
            yield return Shot("panel-free", OverShoulder(run));
            fs.Stop();
        }

        static void Press(UnityEngine.InputSystem.Keyboard kb, UnityEngine.InputSystem.Key key)
        {
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState(key));
            UnityEngine.InputSystem.InputSystem.Update();
        }

        static void Release(UnityEngine.InputSystem.Keyboard kb)
        {
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState());
            UnityEngine.InputSystem.InputSystem.Update();
        }

        /// <summary>Behind the Net at each gate, from the player's side and straight above: markers clear of the frame?</summary>
        IEnumerator NetShots(Runner run)
        {
            Controls.Greeted = true;
            for (int gate = 0; gate < 3; gate++)
            {
                yield return Play(run, "behind", gate, 0.85f);
                Transform t = bot.PlayerBody.transform; Vector3 fw = Pack.Flat(t.forward).normalized;
                yield return Shot("net-eyes-" + gate, (t.position - fw * 2.2f + Vector3.up * 2.2f, run.Net.Mouth + run.Net.Out * 1.2f + Vector3.up * 0.3f));
                yield return Shot("net-top-" + gate, (run.Net.Mouth + run.Net.Out * 1.25f + Vector3.up * 7f, run.Net.Mouth + run.Net.Out * 1.2f), noHud: true);
            }
            run.Stop();
        }

        IEnumerator ShootingShots(Runner run)
        {
            var sh = Shooter.Instance;
            // The worked example (H) on a few spots: waiting on the spot, ghost puck part-way along the route.
            StartGate.AutoStartAfter = 999f;
            foreach (var shot in Shots.All)
            {
                if (shot.Build == null) continue;
                sh.Begin(Shots.IndexOf(shot.Id), out _);
                if (!sh.ExampleOn) sh.ToggleExample();
                foreach (float at in new[] { 0.1f, 0.35f, 0.5f, 0.6f, 0.7f, 0.85f })
                {
                    do { AimStick(sh.CurrentPuck); yield return null; } while (Markers.DemoPhase < at || Markers.DemoPhase > at + 0.1f);
                    // what you see: from your own eyes, turned toward the route (turning doesn't start the clock)
                    Transform tb = bot.PlayerBody.transform;
                    Vector3 look = (sh.Setup.ShootFrom + sh.Setup.Path[0]) * 0.5f, eye = tb.position + Pack.Flat(look - tb.position).normalized * 0.2f + Vector3.up * 1.75f;
                    var cam3 = InsideRink(ShotCam(sh));
                    yield return Shot($"example-{shot.Id}-{at * 100:00}", cam3, before: () => Markers.FadeDemo(cam3.pos));
                    yield return Shot($"example-fp-{shot.Id}-{at * 100:00}", (eye, look), true, hideBody: true, before: () => Markers.FadeDemo(eye));
                }
                sh.Stop();
            }
            if (sh.ExampleOn) { sh.Begin(0, out _); sh.ToggleExample(); sh.Stop(); }
            StartGate.AutoStartAfter = 1.6f;
            Menu.Tab = MenuTab.Shooting;
            Menu.Open();
            yield return Shot("shoot-menu", Rel(run, Rink.Center, -10f, 0f, 1.8f, 16f));
            Menu.Close();
        }

        /// <summary>Behind the skater's spot, a little to the outside, high enough to see spot, route and net.</summary>
        static (Vector3 pos, Vector3 look) ShotCam(Shooter sh)
        {
            var o = sh.Setup; var net = sh.Net;
            Vector3 mid = (o.Start + o.ShootFrom) * 0.5f;
            Vector3 toNet = Pack.Flat(net.Mouth - mid).normalized, side = Vector3.Cross(Vector3.up, toNet);
            Vector3 pos = mid - toNet * 6.5f + side * (Mathf.Sign(Vector3.Dot(mid - net.Mouth, net.Right)) * 1.5f) + Vector3.up * 3.8f;
            return (pos, Vector3.Lerp(mid, net.Mouth, 0.45f));
        }

        // ---------- driving ----------

        /// <summary>Starts a drill and carries the puck along a good line to gate `toGate` (-1 = all the way),
        /// stopping `frac` of the way into that leg.</summary>
        IEnumerator Play(Runner run, string id, int toGate, float frac, float speed = 5f)
        {
            run.Begin(Pack.IndexOf(id), out _);
            while (run.State == RunState.Ready) { AimStick(run.CurrentPuck); yield return null; }
            var l = run.Layout; var puck = run.CurrentPuck;
            var path = new List<Vector3> { puck.transform.position };
            int last = toGate < 0 ? l.Gates.Count : Mathf.Min(toGate, l.Gates.Count);
            for (int i = 0; i < last; i++) path.Add(l.Gates[i].Ideal);
            if (toGate < 0 && l.FinishInNet) { path.Add(run.Net.Mouth - run.Net.Out * 1.5f); path.Add(run.Net.Mouth + run.Net.Out * 0.3f); }
            if (toGate >= 0 && toGate < l.Gates.Count) path.Add(Vector3.Lerp(path[path.Count - 1], l.Gates[toGate].Ideal, frac));
            yield return Carry(run, path, speed);
        }

        /// <summary>A fast snake clear leaves a ghost; a slower rep then shows it pulling ahead, with the split.</summary>
        IEnumerator GhostShots(Runner run)
        {
            Controls.Greeted = true;
            Ghosts.Forget("snake");
            yield return Play(run, "snake", -1, 1f, 6.5f);
            for (float t = 0; t < 3f && run.State == RunState.Running; t += Time.deltaTime) yield return null;
            var g = Ghosts.Get("snake");
            Log($"ghost after the fast clear: {(g != null ? $"{g.Count} samples {g.Time:0.0}s" : "none")} ({run.State} {run.LastReason})");
            yield return Play(run, "snake", 3, 0.3f, 3.5f);
            var v = View.Drills.Ghost?.View;
            Log($"ghost view: {(v != null ? $"visible {v.Visible}, {v.BodyParts} parts, at {v.BodyPosition}" : "none")} split {View.Drills.Split}");
            // The ghost fades by its distance to the camera, so each shot fades it from the shot's own camera.
            var shoulder = OverShoulder(run); var eyes = PlayerView(run, 1.0f, 1.9f); var side = Rel(run, run.Layout.Cones[2], -2f, -9f, 5f);
            System.Action At(Vector3 eye, float t = -1f) => () => { if (v == null) return; if (t >= 0f) v.Show(true, t, View.Drills.Frame); v.FadeFrom(eye); Log($"ghost fade {v.Fade:0.00}"); };
            yield return Shot("ghost-shoulder", shoulder, before: At(shoulder.pos));
            yield return Shot("ghost-eyes", eyes, true, before: At(eyes.pos));
            yield return Shot("ghost-side", side, before: At(side.pos));
            if (v == null || !run.CurrentPuck) yield break;
            // Your puck and the ghost's close together, then on top of each other: the ghost is held at the moment
            // of its run when its puck is 0.5 m past yours, then at the moment it's closest.
            var frame = View.Drills.Frame;
            Vector3 mine = run.CurrentPuck.transform.position;
            float over = 0f, overD = float.MaxValue, near = -1f;
            for (float t = 0f; t <= v.Run.Time; t += 0.005f)
            {
                v.Show(true, t, frame);
                float d = Pack.Flat(v.PuckPosition - mine).magnitude;
                if (d < overD) { overD = d; over = t; }
            }
            for (float t = over; t <= v.Run.Time && near < 0f; t += 0.005f)
            {
                v.Show(true, t, frame);
                if (Pack.Flat(v.PuckPosition - mine).magnitude >= 0.5f) near = t;
            }
            Log($"ghost puck closest {overD:0.00} m at {over:0.00}s; 0.5 m at {near:0.00}s");
            if (near >= 0f)
            {
                yield return Shot("ghost-close-shoulder", shoulder, before: At(shoulder.pos, near));
                yield return Shot("ghost-close-eyes", eyes, true, hideBody: true, before: At(eyes.pos, near));
            }
            yield return Shot("ghost-overlap-shoulder", shoulder, before: At(shoulder.pos, over));
            yield return Shot("ghost-overlap-eyes", eyes, true, hideBody: true, before: At(eyes.pos, over));
        }

        IEnumerator PlayDribbling(Runner run, float frac)
        {
            run.Begin(Pack.IndexOf("hands"), out _);
            while (run.State == RunState.Ready) { AimStick(run.CurrentPuck); yield return null; }
            var l = run.Layout; var puck = run.CurrentPuck; var body = bot.PlayerBody;
            Vector3 side = Vector3.Cross(Vector3.up, l.Facing), b0 = body.transform.position;
            float total = Pack.Flat(l.Gates[0].Mid - b0).magnitude * frac, y = puck.transform.position.y;
            for (float done = 0f; done < total && run.State == RunState.Running;)
            {
                yield return new WaitForFixedUpdate();
                done += 4f * Time.fixedDeltaTime;
                Vector3 b = b0 + l.Facing * done;
                body.Server_Teleport(b, Quaternion.LookRotation(l.Facing));
                Vector3 p = b + l.Facing * 1.6f + side * (0.55f * Mathf.Sin(done * 1.9f)); p.y = y;
                Place(puck, p);
                AimStick(puck);
            }
            yield return Settle(puck);
        }

        IEnumerator Carry(Runner run, List<Vector3> path, float speed)
        {
            var puck = run.CurrentPuck; var body = bot.PlayerBody;
            float y = puck.transform.position.y;
            for (int s = 1; s < path.Count && run.State == RunState.Running; s++)
            {
                Vector3 a = path[s - 1], b = path[s];
                float len = Pack.Flat(b - a).magnitude;
                for (float done = 0f; done < len && run.State == RunState.Running;)
                {
                    yield return new WaitForFixedUpdate();
                    done = Mathf.Min(len, done + speed * Time.fixedDeltaTime);
                    Vector3 p = Vector3.Lerp(a, b, done / Mathf.Max(0.001f, len)); p.y = y;
                    Vector3 heading = Pack.Flat(b - a).normalized;
                    Place(puck, p);
                    body.Server_Teleport(p - heading * 1.6f + Vector3.up * (body.transform.position.y - p.y), Quaternion.LookRotation(heading));
                    AimStick(puck);
                }
            }
            yield return Settle(puck);
        }

        /// <summary>Let the stick come down onto the puck (about 1 s) while the puck is held still, so the stick
        /// can't knock it away before the shot.</summary>
        IEnumerator Settle(Puck puck)
        {
            Vector3 hold = puck.transform.position;
            for (int i = 0; i < 60; i++) { AimStick(puck); yield return new WaitForFixedUpdate(); Place(puck, hold); }
        }

        static void Place(Puck puck, Vector3 p)
        {
            puck.Rigidbody.position = p; puck.transform.position = p;
            puck.Rigidbody.linearVelocity = Vector3.zero;
        }

        void AimStick(Puck puck)
        {
            if (!puck || !bot) return;
            bot.PlayerInput.StickRaycastOriginAngleInput.ServerValue = SelfTest.GroundStick(bot, puck.transform.position, reach);
        }

        // ---------- cameras ----------

        /// <summary>Roughly the player's own eyes: just behind the head, looking down the ice past the puck.</summary>
        (Vector3 pos, Vector3 look) PlayerView(Runner run, float lookAhead, float eye = 1.75f)
        {
            Transform t = bot.PlayerBody.transform;
            Vector3 f = Pack.Flat(t.forward).normalized;
            Vector3 puck = run.CurrentPuck ? run.CurrentPuck.transform.position : t.position + f * 2f;
            return (t.position + f * 0.35f + Vector3.up * eye, puck + f * lookAhead);   // eyes: the head stays behind the lens
        }

        /// <summary>Camera placed in the drill's own frame: `back` metres along its facing (negative = behind),
        /// `side` to the right, `up` high, looking at `target` (+ `lookAhead` along the facing).</summary>
        static (Vector3 pos, Vector3 look) Rel(Runner run, Vector3 target, float back, float side, float up, float lookAhead = 0f)
        {
            Vector3 f = run.Layout != null ? run.Layout.Facing : (run.Net != null ? run.Net.Out : Vector3.forward);
            Vector3 r = Vector3.Cross(Vector3.up, f);
            target.y = Rink.IceY;
            return (target + f * back + r * side + Vector3.up * up, target + f * lookAhead);
        }

        static Vector3 Mid(Vector3 a, Vector3 b) => (a + b) * 0.5f;

        /// <summary>Third person, behind and right of the skater: skater, puck and the cones ahead in the lower
        /// half, arena roof in the upper half (room for a title).</summary>
        (Vector3 pos, Vector3 look) OverShoulder(Runner run)
        {
            Transform t = bot.PlayerBody.transform;
            Vector3 f = Pack.Flat(t.forward).normalized, r = Vector3.Cross(Vector3.up, f);
            Vector3 puck = run.CurrentPuck ? run.CurrentPuck.transform.position : t.position + f * 1.6f;
            return (t.position - f * 3.4f + r * 1.3f + Vector3.up * 2.3f, puck + f * 3.5f + Vector3.up * 1.1f);
        }

        // ---------- rendering ----------

        void SetUpRendering()
        {
            sceneRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            uiRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            var go = new GameObject("PC_CaptureCam");
            cam = go.AddComponent<Camera>();
            cam.fieldOfView = 70f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 500f;
            cam.targetTexture = sceneRT;
            cam.enabled = false;

            var ui = Game.The<UIManager>();
            if (ui && ui.PanelRenderer && ui.PanelSettings)
            {
                ui.PanelSettings.targetTexture = uiRT;
                ui.PanelSettings.clearColor = true;
                ui.PanelSettings.colorClearValue = new Color(0, 0, 0, 0);
                var root = ui.RootVisualElement;
                root.style.display = DisplayStyle.Flex;
            }
            else Debug.LogWarning("[PuckControl][Capture] no UIDocument: shots will have no HUD");
        }

        IEnumerator Shot(string name, (Vector3 pos, Vector3 look) pose, bool firstPerson = false, bool hideBot = false, bool hideBody = false, bool noHud = false, System.Action before = null, Camera through = null)
        {
            // First-person shots: hide the bot's own head like the game hides yours, or the lens sits inside it.
            var hidden = new List<Renderer>();
            if (hideBody)   // first person looking down: keep the stick, hide the torso under the lens
                foreach (var r in bot.PlayerBody.GetComponentsInChildren<Renderer>(true)) { if (r.enabled) { r.enabled = false; hidden.Add(r); } }
            else if (hideBot)
            {
                foreach (var r in bot.PlayerBody.GetComponentsInChildren<Renderer>(true)) if (r.enabled) { r.enabled = false; hidden.Add(r); }
                if (bot.Stick) foreach (var r in bot.Stick.GetComponentsInChildren<Renderer>(true)) if (r.enabled) { r.enabled = false; hidden.Add(r); }
            }
            else if (firstPerson)
                foreach (var head in bot.PlayerBody.GetComponentsInChildren<PlayerHead>(true))
                    foreach (var r in head.GetComponentsInChildren<Renderer>(true))
                        if (r.enabled) { r.enabled = false; hidden.Add(r); }
            var ui = Game.The<UIManager>();
            if (ui)
                foreach (var child in Hud.Host().parent.Children())   // only our HUD and menu, not the game's
                    child.style.visibility = child.name.StartsWith("PuckControl") && !noHud ? Visibility.Visible : Visibility.Hidden;
            if (ui)   // the test server skips the join screens, so the game's black loading overlay never closes
                foreach (var view in new[] { "OverlaysView", "ToastsView" })
                    if (ui.RootVisualElement.Q(view) is VisualElement e) e.style.display = DisplayStyle.None;
            cam.fieldOfView = firstPerson ? (hideBot ? 75f : 88f) : 70f;
            cam.transform.position = pose.pos;
            cam.transform.LookAt(pose.look);
            for (int i = 0; i < 3; i++) yield return new WaitForEndOfFrame();   // HUD layout + text settle
            before?.Invoke();   // after the frame's own updates, so nothing moves it again before the render
            if (through) { through.targetTexture = sceneRT; through.Render(); through.targetTexture = null; }   // the course builder's own camera
            else cam.Render();
            var scene = Read(sceneRT);
            var hud = Read(uiRT);
            var px = scene.GetPixels32(); var over = hud.GetPixels32();
            int hudPixels = 0;
            for (int i = 0; i < px.Length; i++)
            {
                byte a = over[i].a;
                if (a == 0) { px[i].a = 255; continue; }   // glass and gates leave see-through holes in the PNG otherwise
                hudPixels++;
                float k = a / 255f;
                px[i] = new Color32((byte)(over[i].r * k + px[i].r * (1 - k)), (byte)(over[i].g * k + px[i].g * (1 - k)), (byte)(over[i].b * k + px[i].b * (1 - k)), 255);
            }
            scene.SetPixels32(px); scene.Apply();
            string file = Path.Combine(outDir, name + ".png");
            File.WriteAllBytes(file, scene.EncodeToPNG());
            Debug.Log($"[PuckControl][Capture] wrote {file} (hud pixels {hudPixels})");
            Destroy(scene); Destroy(hud);
            foreach (var r in hidden) if (r) r.enabled = true;
        }

        static Texture2D Read(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            return tex;
        }

        static void Log(string s) => Debug.Log("[PuckControl][Capture] " + s);

        void Quit(string why)
        {
            Debug.Log("[PuckControl][Capture] " + why);
            Application.Quit(0);
        }
    }
}
