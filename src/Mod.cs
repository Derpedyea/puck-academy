// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace PuckControl
{
    public class PuckControlMod : IPuckPlugin
    {
        internal static PuckControlMod Instance;
        Harmony harmony;
        GameObject hostObject;

        public bool OnEnable()
        {
            try
            {
                if (GameObject.Find("PuckControl")) { Debug.LogWarning("[PuckControl] Already loaded - skipping second copy"); return false; }
                Instance = this;
                Store.Load();
                Courses.Load();
                hostObject = new GameObject("PuckControl");
                UnityEngine.Object.DontDestroyOnLoad(hostObject);
                hostObject.AddComponent<ServerLoop>();
                hostObject.AddComponent<Controls>();
                // headless checks (tools/): one component each, on a server this starts unless the check joins one as a client
                var check = EnvIs("SELFTEST") ? hostObject.AddComponent<SelfTest>()
                    : EnvIs("CAPTURE") ? hostObject.AddComponent<Capture>()
                    : EnvIs("PACE") ? hostObject.AddComponent<Pace>()
                    : EnvIs("NETTEST") ? hostObject.AddComponent<NetTest>()
                    : EnvIs("LAGTEST") ? hostObject.AddComponent<LagTest>()
                    : EnvIs("GOALIETEST") ? hostObject.AddComponent<GoalieTest>() : (MonoBehaviour)null;
                if (check && !EnvIs("NETTEST", "client") && !EnvIs("LAGTEST", "client") && !EnvIs("LAGTEST", "practice")) check.StartCoroutine(NoBackend.StartServer());
                harmony = new Harmony("fyi.mnpl.puckcontrol");
                harmony.PatchAll(typeof(PuckControlMod).Assembly);
                EventManager.Subscribe<ServerStopped>(OnServerStopped);
                EventManager.Subscribe<PracticeHostRequested>(OnPractice);
                UIManager.RegisterView(hostObject.AddComponent<MenuView>());
                UIManager.RegisterView(hostObject.AddComponent<BuilderView>());
                Ping.Init();
                Lag.Migrate();
                Debug.Log("[PuckControl] Enabled - " + Pack.Drills.Count + " drills");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[PuckControl] Failed to enable: " + e);
                return false;
            }
        }

        static bool EnvIs(string check, string value = null)
        {
            var v = Environment.GetEnvironmentVariable("PUCKCONTROL_" + check);
            return value == null ? !string.IsNullOrEmpty(v) : v == value;
        }

        public bool OnDisable()
        {
            try
            {
                harmony?.UnpatchSelf();
                EventManager.Unsubscribe<ServerStopped>(OnServerStopped);
                EventManager.Unsubscribe<PracticeHostRequested>(OnPractice);
                Ping.Dispose();
                Sessions.Clear();
                Builder.Destroy();
                View.Reset();
                Courses.Dispose();
                Hud.Destroy();
                Pieces.Dispose();
                if (hostObject) UnityEngine.Object.Destroy(hostObject);
                Instance = null;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[PuckControl] Failed to disable: " + e);
                return false;
            }
        }

        void OnServerStopped(ServerStopped _)
        {
            Sessions.Clear();
            Goalies.Forget();
            Menu.Close();
            Builder.Close();
            Controls.ResetGreeting();
            Controls.InPractice = false;
        }

        /// <summary>Play > Training > Practice was clicked (the game then hosts a 1-player practice server).</summary>
        void OnPractice(PracticeHostRequested _) => Controls.InPractice = true;

        /// <summary>Returns true if the command was ours (so the game won't answer "Unknown command").</summary>
        internal bool HandleCommand(ulong clientId, string command, string[] args) => Sessions.OnCommand(clientId, command, args);
    }

    /// <summary>The /pc commands that are about you rather than the ice: they run on your own PC (the server passes
    /// them back), since your records and menu live there.</summary>
    internal static class Commands
    {
        static readonly string[] Help =
        {
            Pack.Title + " - " + "press F6 for the menu, M in the menu switches mode",
            "/pc <1-9 | name> start a drill  ·  /pc shoot <1-9 | name> start shooting  ·  /pc free free skate  ·  /pc list  ·  /pc next  ·  /pc retry  ·  /pc stop",
            "/pc flip - use the other net  ·  /pc reset - wipe your medals and best times  ·  shooting: H shows how",
        };

        public static void Local(string a)
        {
            switch (a)
            {
                case "list":
                case "menu":
                    Menu.Open();
                    for (int i = 0; i < Pack.Drills.Count; i++)
                    {
                        var d = Pack.Drills[i]; var r = Store.Get(d.Id);
                        Chat.Local($"{i + 1}. {d.Name} ({d.Id}) - {(r.Best > 0 ? $"{r.Medal} {r.Best:0.0}s" : "not cleared")}", "#b8b8b8");
                    }
                    for (int i = 0; i < Shots.All.Count; i++)
                    {
                        var d = Shots.All[i]; var r = Store.Get(d.RecordId);
                        Chat.Local($"shoot {i + 1}. {d.Name} ({d.Id}) - {(r.Clears > 0 ? $"{r.Medal} {r.Best:0}/{Shots.RoundShots}" : "not played")}", "#b8b8b8");
                    }
                    break;
                case "reset":
                    Store.ResetAll();
                    Chat.Local("Medals and best times wiped.", "#b8b8b8");
                    break;
                default:
                    foreach (var line in Help) Chat.Local(line, "#b8b8b8");
                    break;
            }
        }
    }

    /// <summary>Our /pc commands, before the game looks them up in its own list (and answers "Unknown command").</summary>
    [HarmonyPatch(typeof(ChatCommandRouter), nameof(ChatCommandRouter.Route))]
    internal static class ChatCommandPatch
    {
        static bool Prefix(Player player, string name, string[] args)
        {
            if (!player || PuckControlMod.Instance == null) return true;
            try
            {
                return !PuckControlMod.Instance.HandleCommand(player.OwnerClientId, name, args);
            }
            catch (Exception e)
            {
                Debug.LogError("[PuckControl] Command failed: " + e);
                return true;
            }
        }
    }

    // Practice tracks its own respawned puck separately from the one managed by the player's session.
    [HarmonyPatch(typeof(PracticeGameMode<PracticeGameModeConfig>), "HandlePlayerPuckRespawnRequested")]
    internal static class PracticePuckPatch
    {
        static bool Prefix(Player player)
        {
            return Sessions.Get(player, create: false)?.Active == null;
        }
    }

    internal enum Mode { Drills, Shooting, FreeSkate }

    /// <summary>Client side: the two modes behind one set of keys. Each call is a request to the server (this same
    /// process in Practice); what happens comes back as state, see View.</summary>
    internal static class Modes
    {
        public static int Count(Mode m) => m == Mode.Drills ? Pack.Drills.Count : m == Mode.Shooting ? Shots.All.Count : 1;
        public static MenuTab Tab(Mode m) => m == Mode.Drills ? (View.Drills.Drill?.Course != null ? MenuTab.Courses : MenuTab.Drills) : m == Mode.Shooting ? (View.Shooting.Pack != null ? MenuTab.Courses : MenuTab.Shooting) : MenuTab.FreeSkate;

        public static Mode? Active => View.Active;

        public static bool Start(Mode m, int index, out string error)
        {
            if (!View.CanTrain(out error)) return false;
            PuckControl.Menu.Tab = Tab(m);
            View.Request("start", m, index);
            return true;
        }

        public static void Stop() { if (View.Available) View.Request("stop"); }
        public static void Retry() { if (Active != null) View.Request("retry"); }
        public static void ToggleExample() { if (Active == Mode.Shooting) View.Request("example"); }
        public static void Flip() { if (View.Available) View.Request("flip"); }
        /// <summary>Free skate keys: "puck" (to your stick) or "spot" (set the reset spot here).</summary>
        public static void Act(string action) { if (Active == Mode.FreeSkate) View.Request("act", Mode.FreeSkate, null, action); }

        public static bool Next(out string error)
        {
            if (Active == Mode.FreeSkate) { error = "Free skate has no next - pick a drill or shot in the menu."; return false; }
            if (!View.CanTrain(out error)) return false;
            View.Request("next");
            return true;
        }
    }

    internal static class Chat
    {
        /// <summary>Server: a chat line to one client (default: this process's own).</summary>
        public static void Send(string text, string color, ulong? clientId = null)
        {
            var cm = Game.The<ChatManager>();
            var nm = NetworkManager.Singleton;
            if (!cm || !nm || !nm.IsServer) return;
            cm.Server_SendChatMessage("<b>[" + Pack.Title + "]</b> " + text, color, clientId ?? nm.LocalClientId);
        }

        /// <summary>Client: a chat line only you see, added straight to your own chat (no server involved).</summary>
        public static void Local(string text, string color)
        {
            var cm = Game.The<ChatManager>();
            if (!cm) return;
            cm.AddChatMessage(ChatMessage.CreateSystem(StringUtils.WrapInColor("<b>[" + Pack.Title + "]</b> " + text, color)));
        }
    }

    /// <summary>Keyboard shortcuts + per-frame HUD refresh.</summary>
    internal sealed class Controls : MonoBehaviour
    {
        static readonly Key[] Digits = { Key.Digit0, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };

        void Update()
        {
            try
            {
                View.Tick();
                Ping.Tick();
                Hud.Tick();
                Builder.Tick();
                var kb = Keyboard.current;
                if (kb == null || Typing() || !View.Available) return;
                if (Builder.IsOpen) return;   // it has its own keys
                Greet();
                var cfg = Store.Config;
                if (Menu.PollRebind(kb)) return;   // waiting for a key in Options: it's not a shortcut
                if (Menu.RateOpen) { if (Pressed(kb, cfg.MenuKey)) Menu.Close(); return; }
                if (Builder.Testing && Pressed(kb, cfg.MenuKey)) { Builder.Return(); return; }
                if (Pressed(kb, cfg.MenuKey)) Menu.Toggle();

                if (Menu.IsOpen)
                {
                    if (Pressed(kb, cfg.ModeKey) || kb.rightArrowKey.wasPressedThisFrame) Menu.NextTab();
                    else if (kb.leftArrowKey.wasPressedThisFrame) Menu.PrevTab();
                    for (int i = 0; i < Digits.Length; i++)
                    {
                        if (!kb[Digits[i]].wasPressedThisFrame) continue;
                        if (i == 0) { Modes.Stop(); Menu.Close(); }
                        else Menu.PickNumber(i);
                    }
                    return;
                }
                if (Modes.Active == null) return;
                if (Modes.Active == Mode.FreeSkate)
                {
                    if (Pressed(kb, cfg.PuckKey)) Modes.Act("puck");
                    else if (Pressed(kb, cfg.SpotKey)) Modes.Act("spot");
                    else if (Pressed(kb, cfg.RetryKey)) Modes.Retry();
                    return;
                }
                if (Modes.Active == Mode.Shooting && Pressed(kb, cfg.HelpKey)) Modes.ToggleExample();
                else if (Pressed(kb, cfg.RetryKey)) Modes.Retry();
                else if (Pressed(kb, cfg.NextKey) && !Modes.Next(out var e2)) Chat.Local(e2, "#e74c3c");
            }
            catch (Exception e)
            {
                Debug.LogError("[PuckControl] " + e);
                enabled = false;
            }
        }

        /// <summary>Set once the join hint has been shown this session (tests set it to keep it off their shots).</summary>
        internal static bool Greeted;
        internal static void ResetGreeting() => Greeted = false;
        /// <summary>This server is the game's Practice (set when Play > Practice is clicked, cleared when it stops).</summary>
        internal static bool InPractice;

        /// <summary>Once per session, when you're first on the ice: in Practice the menu opens by itself; elsewhere
        /// a hint says where it is.</summary>
        static void Greet()
        {
            if (Greeted || Modes.Active != null || !View.Allowed) return;
            bool autoOpen = InPractice && Store.Config.AutoOpenMenu;
            if (!autoOpen && !Store.Config.JoinHint) return;
            var p = Runner.LocalPlayer();
            if (!p || !p.PlayerBody) return;
            Greeted = true;
            if (autoOpen) { Menu.Open(); return; }
            var k = Store.Config.MenuKey;
            Chat.Local($"Press {k} to open the training menu (drills and shooting).", "#f1c40f");
            Hud.ShowBanner($"Press {k}", $"for {Pack.Title} training", 5f);
        }

        static bool Pressed(Keyboard kb, string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            // Single characters follow the keyboard layout (AZERTY etc.); names like F6 map to Key enum.
            KeyControl k = key.Length == 1 ? kb.FindKeyOnCurrentKeyboardLayout(key) : null;
            if (k == null && Enum.TryParse<Key>(key, true, out var parsed) && parsed != Key.None) k = kb[parsed];
            return k != null && k.wasPressedThisFrame;
        }

        static bool Typing()
        {
            // Chat, or any of the game's windows. Our own menu blocks the game's keys too; that must not block its own.
            var ui = GlobalStateManager.UIState;
            return (ui.IsMouseRequired || ui.IsGameInputBlocked) && !Menu.IsOpen;
        }
    }
}
