// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;

namespace PuckControl
{
    /// <summary>Our menu as one of the game's own UI views: it gets the mouse, holds the player still, dims the scene,
    /// fades and takes Esc the same way Puck's windows do, and is rebuilt when the game reloads its UI.</summary>
    internal sealed class MenuView : UIView
    {
        public override void Awake()
        {
            base.Awake();
            InputCapture = UIInputCapture.WhileVisible;
        }

        public override void OnDestroy()
        {
            UIManager.UnregisterView(this);
            base.OnDestroy();
        }

        public override bool DimsScene => true;
        protected override bool ShouldBeVisible => Menu.IsOpen;
        protected override UITransition ShowTransition => FadeTransition.Window;
        protected override VisualElement ResolveView(VisualElement root) => Menu.Build(root);

        /// <summary>Esc closes our menu instead of opening the pause menu on top of it.</summary>
        protected override bool HandleCancel()
        {
            if (!Menu.IsOpen) return false;
            if (Menu.Rebinding) Menu.CancelRebind();
            else Menu.Close();
            return true;
        }
    }

    internal enum MenuTab { Drills, Courses, Shooting, FreeSkate, Ping, Options }

    /// <summary>
    /// The F6 menu, styled after Puck's own windows: a Settings-style window (header, red close button, white
    /// selected tab). Drills and shots are a calm list with one big preview of the hovered one (borrowed from Mario
    /// Tennis Fever's court select / Switch Sports' menus), and Options is a Settings-style list. Where
    /// it can, it clones the game's own UXML templates (close button, toggle row, key-bind row) so they match
    /// exactly; if a game update renames them it falls back to look-alikes.
    /// </summary>
    internal static class Menu
    {
        // Puck's own palette (read off its Settings window).
        internal static readonly Color Window = new Color(0.196f, 0.196f, 0.196f);
        internal static readonly Color Row = new Color(0.251f, 0.251f, 0.251f);
        internal static readonly Color Input = new Color(0.176f, 0.176f, 0.176f);
        internal static readonly Color Ink = Color.white;
        internal static readonly Color Dim = new Color(0.75f, 0.75f, 0.75f);
        internal static readonly Color Danger = new Color(0.784f, 0f, 0f);
        internal static readonly Color Bad = new Color(1f, 0.45f, 0.4f);

        internal const float ListW = 400f, PreviewW = 800f, PreviewH = 450f, Gap = 12f, BodyH = 616f;

        internal static VisualElement Root => view;
        static VisualElement view, window, rateWindow, tabsRow, body, footer;
        static Label hint;
        static string hintText, statusText;
        static bool statusBad;
        static Button stopButton;
        static readonly Dictionary<MenuTab, Button> tabButtons = new Dictionary<MenuTab, Button>();
        static readonly List<VisualElement> tiles = new List<VisualElement>();
        static float statusUntil;

        public static bool IsOpen { get; private set; }
        public static MenuTab Tab = MenuTab.Drills;

        /// <summary>Self-test hooks: the i-th list row on the current tab; start rebinding the i-th key row; the status line.</summary>
        internal static VisualElement Tile(int i) => i >= 0 && i < tiles.Count ? tiles[i] : null;
        internal static void TestRebind(int i) => BeginRebind(rows[i]);
        internal static string StatusText => statusText;

        // ---------- open / close ----------

        public static void Toggle() { if (IsOpen) Close(); else Open(); }

        public static void Open()
        {
            if (view == null) return;   // no game UI (a dedicated server), or not attached yet
            RateOpen = false;
            if (!IsOpen && Modes.Active is Mode active) Tab = Modes.Tab(active);
            Fill();
            Show(window);
            IsOpen = true;
        }

        public static void Close()
        {
            CancelRebind();
            SavePing();
            IsOpen = RateOpen = false;
        }

        /// <summary>One view, two windows: the menu and "rate it".</summary>
        static void Show(VisualElement w)
        {
            window.style.display = w == window ? DisplayStyle.Flex : DisplayStyle.None;
            rateWindow.style.display = w == rateWindow ? DisplayStyle.Flex : DisplayStyle.None;
            Hud.ClearBanner();   // e.g. the join hint: it sits right over the menu
            view.BringToFront();
        }

        public static void Destroy()
        {
            Close();
            view = null;
        }

        public static void SetTab(MenuTab t)
        {
            CancelRebind();
            SavePing();
            Tab = t;
            if (IsOpen) Fill();
        }

        const int TabCount = 6;
        public static void NextTab() => SetTab((MenuTab)(((int)Tab + 1) % TabCount));
        public static void PrevTab() => SetTab((MenuTab)(((int)Tab + TabCount - 1) % TabCount));

        /// <summary>Number key on a list tab.</summary>
        public static void PickNumber(int n)
        {
            if (Tab == MenuTab.Options || Tab == MenuTab.Ping || Tab == MenuTab.Courses) return;
            var mode = Tab == MenuTab.Drills ? Mode.Drills : Tab == MenuTab.Shooting ? Mode.Shooting : Mode.FreeSkate;
            if (n >= 1 && n <= Modes.Count(mode)) Pick(mode, n - 1);
        }

        public static void Pick(Mode mode, int index)
        {
            Close();
            if (!Modes.Start(mode, index, out var err)) Chat.Local(err, "#e74c3c");
        }

        // ---------- building ----------

        static VisualTreeAsset tplToggle, tplKey;

        /// <summary>The game's own row templates, taken from its Settings window.</summary>
        static void FindTemplates(VisualElement root)
        {
            VisualTreeAsset T(string name) => root.Q<TemplateContainer>(name)?.templateSource;
            tplToggle = T("ShowPlayerUsernamesToggle");
            tplKey = T("MoveForwardKeyBindInput");
            if (!tplToggle || !tplKey)
                Debug.LogWarning($"[PuckControl] Some game templates are missing (toggle {(bool)tplToggle}, key {(bool)tplKey}); using look-alikes");
        }

        /// <summary>Builds the view in the game's UI root (the game calls this again if it reloads its UI).</summary>
        internal static VisualElement Build(VisualElement root)
        {
            IsOpen = RateOpen = false;
            FindTemplates(root);
            view = new VisualElement { name = "PuckControlMenu", pickingMode = PickingMode.Position };
            view.AddToClassList("view");
            view.style.position = Position.Absolute;
            view.style.left = 0; view.style.right = 0; view.style.top = 0; view.style.bottom = 0;
            view.style.alignItems = Align.Center;
            view.style.justifyContent = Justify.Center;
            view.RegisterCallback<ClickEvent>(ev => { if (ev.target == view) Close(); });
            BuildMenu();
            BuildRate();
            root.Add(view);
            return view;
        }

        /// <summary>The game's own window: title bar, red close button, its background. `content` is padded to line up
        /// with the title and the close button (the window itself doesn't pad what's in it).</summary>
        internal static UI.Window GameWindow(string title, float width, out VisualElement content, VisualElement over = null, Action close = null)
        {
            var w = new UI.Window { Title = title, Closable = true, pickingMode = PickingMode.Position };
            w.CloseClicked += close ?? Close;
            w.style.width = width;
            w.RegisterCallback<ClickEvent>(ev => ev.StopPropagation());
            content = new VisualElement { pickingMode = PickingMode.Ignore };
            content.style.paddingLeft = 16; content.style.paddingRight = 16; content.style.paddingTop = 8; content.style.paddingBottom = 16;
            w.Add(content);
            (over ?? view).Add(w);
            return w;
        }

        static void BuildMenu()
        {
            window = GameWindow(Pack.Title.ToUpperInvariant(), ListW + Gap + PreviewW + 32, out var content);

            // tabs, like Settings: white = selected
            tabsRow = Row0();
            tabsRow.style.marginBottom = 10;
            foreach (MenuTab t in Enum.GetValues(typeof(MenuTab)))
            {
                var b = new Button(() => SetTab(t)) { text = TabName(t) };
                b.AddToClassList("button");
                b.style.flexGrow = 1; b.style.flexBasis = 0;
                b.style.height = 46;
                b.style.marginLeft = t == MenuTab.Drills ? 0 : 4; b.style.marginRight = 0;
                b.style.fontSize = 24;
                b.style.unityFontStyleAndWeight = FontStyle.Bold;
                NoBorder(b);
                tabButtons[t] = b;
                tabsRow.Add(b);
            }
            content.Add(tabsRow);

            body = new VisualElement { pickingMode = PickingMode.Ignore };
            body.style.height = BodyH;
            content.Add(body);

            footer = Row0();
            footer.style.marginTop = 12;
            footer.style.minHeight = 44;
            hint = Text(footer, 18, Dim, true);
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.flexGrow = 1; hint.style.flexShrink = 1;
            stopButton = new Button(() => { Modes.Stop(); Close(); }) { text = "STOP TRAINING" };
            stopButton.AddToClassList("button");
            stopButton.style.height = 44; stopButton.style.fontSize = 22;
            stopButton.style.unityFontStyleAndWeight = FontStyle.Bold;
            NoBorder(stopButton);
            footer.Add(stopButton);
            content.Add(footer);
        }

        static string TabName(MenuTab t) => t == MenuTab.Drills ? "DRILLS" : t == MenuTab.Courses ? "COURSES" : t == MenuTab.Shooting ? "SHOOTING" : t == MenuTab.FreeSkate ? "FREE SKATE" : t == MenuTab.Ping ? "PING" : "OPTIONS";

        static void Fill()
        {
            foreach (var kv in tabButtons)
            {
                bool on = kv.Key == Tab;
                kv.Value.style.backgroundColor = on ? Ink : Row;
                kv.Value.style.color = on ? Window : Ink;
            }
            body.Clear();
            tiles.Clear();
            rows.Clear();
            var c = Store.Config;
            if (Tab == MenuTab.Options)
            {
                BuildOptions();
                hintText = $"CLICK A KEY BOX TO CHANGE IT  ·  {c.ModeKey} / ARROWS: SWITCH TAB  ·  {c.MenuKey} OR ESC: CLOSE";
            }
            else if (Tab == MenuTab.Courses)
            {
                Courses.BuildTab(body);
                hintText = Courses.Hint;
            }
            else if (Tab == MenuTab.Ping)
            {
                BuildPing();
                hintText = PingHint();
            }
            else if (Tab == MenuTab.FreeSkate)
            {
                BuildFree();
                hintText = $"CLICK START OR PRESS 1  ·  KEYS CHANGE IN OPTIONS  ·  ESC CLOSES";
            }
            else
            {
                BuildList(Tab == MenuTab.Drills ? Mode.Drills : Mode.Shooting);
                hintText = View.CanTrain(out var why) ? $"CLICK OR PRESS 1-9 TO START  ·  {c.ModeKey} SWITCHES TAB  ·  ESC CLOSES" : why.ToUpperInvariant();
            }
            stopButton.style.display = Modes.Active != null ? DisplayStyle.Flex : DisplayStyle.None;
            ShowFooter();
        }

        static void ShowFooter()
        {
            if (hint == null) return;
            bool st = !string.IsNullOrEmpty(statusText) && (Time.unscaledTime < statusUntil || rebinding != null);
            hint.text = st ? statusText : hintText;
            hint.style.color = st ? (statusBad ? Bad : Ink) : Dim;
        }

        // ---------- drills / shots: list + one big preview ----------

        static VisualElement preview;
        static Label pvTitle, pvText, pvBest, pvGold;
        static VisualElement pvChip;
        static Button pvStart;
        static int shown = -1;
        static Mode listMode;

        static void BuildList(Mode mode)
        {
            listMode = mode;
            var split = Row0();
            split.style.alignItems = Align.FlexStart;
            body.Add(split);

            var list = new VisualElement { pickingMode = PickingMode.Ignore };
            list.style.width = ListW;
            split.Add(list);
            int count = Modes.Count(mode);
            int current = CurrentIndex(mode);
            for (int i = 0; i < count; i++) list.Add(MakeRow(mode, i, i == current));

            // preview: big image, name, objective, best / gold, START
            preview = new VisualElement { pickingMode = PickingMode.Ignore };
            preview.style.width = PreviewW;
            preview.style.marginLeft = Gap;
            var img = new VisualElement { name = "img", pickingMode = PickingMode.Ignore };
            img.style.width = PreviewW; img.style.height = PreviewH;
            img.style.backgroundColor = Row;
            img.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            preview.Add(img);
            pvTitle = Text(preview, 34, Ink, true);
            pvTitle.style.marginTop = 8;
            pvText = Text(preview, 18, Dim);
            pvText.style.whiteSpace = WhiteSpace.Normal;
            pvText.style.height = 46;
            var foot = Row0();
            foot.style.marginTop = 8;
            pvChip = new VisualElement { pickingMode = PickingMode.Ignore };
            pvChip.style.width = 16; pvChip.style.height = 16; pvChip.style.marginRight = 10;
            foot.Add(pvChip);
            pvBest = Text(foot, 22, Ink, true);
            pvBest.style.marginBottom = 0; pvBest.style.marginRight = 18;
            pvGold = Text(foot, 22, Dim, true);
            pvGold.style.marginBottom = 0; pvGold.style.flexGrow = 1;
            pvStart = new Button(() => Pick(listMode, shown)) { text = "START" };
            pvStart.AddToClassList("button");
            pvStart.style.width = 200; pvStart.style.height = 52;
            pvStart.style.fontSize = 26; pvStart.style.unityFontStyleAndWeight = FontStyle.Bold;
            pvStart.style.backgroundColor = Ink; pvStart.style.color = Window;
            pvStart.style.marginLeft = 0; pvStart.style.marginRight = 0;
            NoBorder(pvStart);
            foot.Add(pvStart);
            preview.Add(foot);
            split.Add(preview);

            shown = -1;
            Show(mode, current >= 0 ? current : 0);
        }

        static int CurrentIndex(Mode mode) =>
            Modes.Active != mode ? -1 : mode == Mode.Shooting ? View.Shooting.Index : View.Drills.DrillIndex;

        static VisualElement MakeRow(Mode mode, int i, bool current)
        {
            bool shoot = mode == Mode.Shooting;
            string name = shoot ? Shots.All[i].Name : Pack.Drills[i].Name;
            var rec = Store.Get(shoot ? Shots.All[i].RecordId : Pack.Drills[i].Id);

            var row = Row0();
            row.pickingMode = PickingMode.Position;
            row.style.height = 62;
            row.style.marginBottom = 6;
            row.style.paddingLeft = 14; row.style.paddingRight = 14;
            var num = Text(row, 20, Dim, true);
            num.text = (i + 1).ToString();
            num.style.width = 30; num.style.marginBottom = 0;
            var label = Text(row, 22, Ink, true);
            label.text = name.ToUpperInvariant();
            label.style.flexGrow = 1; label.style.marginBottom = 0;
            if (current)
            {
                var playing = Text(row, 14, Dim, true);
                playing.text = "PLAYING";
                playing.style.marginRight = 12; playing.style.marginBottom = 0;
            }
            var chip = new VisualElement { pickingMode = PickingMode.Ignore };
            chip.style.width = 14; chip.style.height = 14;
            chip.style.backgroundColor = Hud.MedalColor(rec.Medal);
            if (rec.Medal != Medal.None) row.Add(chip);   // only earned medals: empty chips on every row are noise

            void Paint(bool on)
            {
                row.style.backgroundColor = on ? Ink : Row;
                foreach (var l in row.Query<Label>().ToList()) l.style.color = on ? Window : (l == label ? Ink : Dim);
            }
            row.userData = (Action<bool>)Paint;
            Paint(current);
            int index = i;
            row.RegisterCallback<PointerEnterEvent>(_ => Show(mode, index));
            row.RegisterCallback<ClickEvent>(ev => { ev.StopPropagation(); Click(); Pick(mode, index); });
            tiles.Add(row);
            return row;
        }

        /// <summary>Puts drill / shot `i` in the preview and highlights its row (white, like the selected tab).</summary>
        static void Show(Mode mode, int i)
        {
            if (i == shown || i < 0 || i >= tiles.Count) return;
            if (shown >= 0 && shown < tiles.Count) (tiles[shown].userData as Action<bool>)?.Invoke(false);
            shown = i;
            (tiles[i].userData as Action<bool>)?.Invoke(true);
            bool shoot = mode == Mode.Shooting;
            string id = shoot ? Shots.All[i].RecordId : Pack.Drills[i].Id;
            var rec = Store.Get(id);
            var tex = Thumb(id);
            var img = preview.Q("img");
            img.style.backgroundImage = tex ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
            pvTitle.text = (shoot ? Shots.All[i].Name : Pack.Drills[i].Name).ToUpperInvariant();
            pvText.text = shoot ? Shots.All[i].Objective : Pack.Drills[i].Objective;
            pvChip.style.backgroundColor = Hud.MedalColor(rec.Medal);
            pvChip.style.display = rec.Medal == Medal.None ? DisplayStyle.None : DisplayStyle.Flex;
            if (shoot)
            {
                pvBest.text = rec.Clears > 0 ? $"BEST {rec.Best:0}/{Shots.RoundShots}" : "NOT PLAYED YET";
                pvGold.text = $"GOLD AT {Shots.Need(Medal.Gold, Shots.RoundShots)}/{Shots.RoundShots}";
            }
            else
            {
                pvBest.text = rec.Best > 0 ? $"BEST {rec.Best:0.0}S" : "NOT CLEARED YET";
                pvGold.text = $"GOLD UNDER {Pack.Drills[i].Gold:0.#}S";
            }
        }

        // ---------- free skate: the binds on the left, the same big preview on the right ----------

        static void BuildFree()
        {
            var c = Store.Config;
            bool on = Modes.Active == Mode.FreeSkate;
            var split = Row0();
            split.style.alignItems = Align.FlexStart;
            body.Add(split);

            var list = new VisualElement { pickingMode = PickingMode.Ignore };
            list.style.width = ListW;
            split.Add(list);
            BindRow(list, c.PuckKey, "PUCK TO YOUR STICK");
            BindRow(list, c.RetryKey, "BACK TO YOUR SPOT");
            BindRow(list, c.SpotKey, "SET YOUR SPOT HERE");
            BindRow(list, c.MenuKey, "MENU");
            GoalieRow(list);

            var pv = new VisualElement { pickingMode = PickingMode.Ignore };
            pv.style.width = PreviewW;
            pv.style.marginLeft = Gap;
            var img = new VisualElement { pickingMode = PickingMode.Ignore };
            img.style.width = PreviewW; img.style.height = PreviewH;
            img.style.backgroundColor = Row;
            img.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            var tex = Thumb("freeskate");
            if (tex) img.style.backgroundImage = new StyleBackground(tex);
            pv.Add(img);
            var t = Text(pv, 34, Ink, true);
            t.text = "FREE SKATE";
            t.style.marginTop = 8;
            var d = Text(pv, 18, Dim);
            d.style.whiteSpace = WhiteSpace.Normal;
            d.style.height = 46;
            d.text = $"No clock, no gates. Skate around and practise whatever you like. Save a spot ({c.SpotKey}) and jump back to it ({c.RetryKey}) to repeat a move.";
            var foot = Row0();
            foot.style.marginTop = 8;
            foot.style.justifyContent = Justify.FlexEnd;
            var start = new Button(() => { if (on) Close(); else Pick(Mode.FreeSkate, 0); }) { name = "FreeSkateStart", text = on ? "KEEP SKATING" : "START" };
            start.AddToClassList("button");
            start.style.width = 240; start.style.height = 52;
            start.style.fontSize = 26; start.style.unityFontStyleAndWeight = FontStyle.Bold;
            start.style.backgroundColor = Ink; start.style.color = Window;
            start.style.marginLeft = 0; start.style.marginRight = 0;
            NoBorder(start);
            foot.Add(start);
            pv.Add(foot);
            split.Add(pv);
        }

        // AI goalie: OFF / EASY / NORMAL / HARD, white = selected like the tab row. The server owns the level and
        // tells every modded client (View.Goalie); a click asks it, and the host-only refusal comes back as the status line.
        static readonly List<Action> goaliePaint = new List<Action>();

        static void GoalieRow(VisualElement list)
        {
            goaliePaint.Clear();
            if (!View.Available) return;
            var headRow = Row0();
            headRow.style.marginTop = 18; headRow.style.marginBottom = 6;
            list.Add(headRow);
            var head = Text(headRow, 22, Ink, true);
            head.text = "AI GOALIE";
            head.style.marginBottom = 0;
            // Still being tuned (it plays like a human goalie but isn't final), so it says so.
            var beta = Text(headRow, 13, Dim, true);
            beta.text = "BETA";
            beta.style.marginLeft = 10; beta.style.marginBottom = 0;
            beta.style.paddingLeft = 6; beta.style.paddingRight = 6; beta.style.paddingTop = 1; beta.style.paddingBottom = 1;
            Border(beta, 1.5f, Dim);
            var row = Row0();
            row.style.marginBottom = 8;
            foreach (var lv in new[] { "off", "easy", "normal", "hard" })
            {
                var b = new Button(() => { Click(); View.Request("goalie", action: lv); }) { name = "Goalie-" + lv, text = lv.ToUpperInvariant() };
                b.AddToClassList("button");
                b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.width = StyleKeyword.Auto;
                b.style.height = 52; b.style.fontSize = 20; b.style.paddingLeft = 0; b.style.paddingRight = 0; b.style.unityTextAlign = TextAnchor.MiddleCenter;
                b.style.marginLeft = lv == "off" ? 0 : 4; b.style.marginRight = 0; b.style.marginTop = 0; b.style.marginBottom = 0;
                b.style.unityFontStyleAndWeight = FontStyle.Bold;
                NoBorder(b);
                goaliePaint.Add(() => { bool on = View.Goalie == lv; b.style.backgroundColor = on ? Ink : Row; b.style.color = on ? Window : Ink; });
                row.Add(b);
            }
            list.Add(row);
            var what = Text(list, 18, Dim);
            what.style.whiteSpace = WhiteSpace.Normal;
            goaliePaint.Add(() => what.text = GoalieText(View.Goalie));
            foreach (var u in goaliePaint) u();
        }

        static string GoalieText(string level) =>
            level == "easy" ? "Sees the shot 0.30 s late and often misreads it."
            : level == "normal" ? "Sees the shot 0.20 s late. Reads most of them."
            : level == "hard" ? "Sees the shot 0.13 s late. High corners are the way in."
            : "Puts a bot goalie in each empty net to shoot at. Host only. Drills and shooting spots take it out.";

        /// <summary>The server told us the goalie level: repaint the row if it's showing.</summary>
        internal static void OnGoalie() { if (IsOpen && Tab == MenuTab.FreeSkate) foreach (var u in goaliePaint) u(); }

        /// <summary>A key cap and what it does, in a list row (display only: change keys in Options).</summary>
        static void BindRow(VisualElement list, string key, string what)
        {
            var row = Row0();
            row.style.height = 62;
            row.style.marginBottom = 6;
            row.style.paddingLeft = 14; row.style.paddingRight = 14;
            row.style.backgroundColor = Row;
            var cap = Hud.KeyCap(key);
            cap.style.marginRight = 14;
            row.Add(cap);
            var label = Text(row, 22, Ink, true);
            label.text = what;
            label.style.marginBottom = 0;
            list.Add(row);
        }

        // ---------- ping: your real ping to each region, pick one to practise with it ----------
        // Laid out like Puck's own server browser (a "NNms" column, sorted by ping) and New Server window
        // (regions named by city and continent); the slider is a clone of Settings' max matchmaking ping slider.

        static int pingVersion = -1;
        static float lastAutoTest = -999f;
        static bool pingDirty;
        static readonly List<Action> pingRowUpdaters = new List<Action>();
        static VisualElement pgBars;
        static Label pgMs, pgWhere, pgText;
        static SliderInt pgSlider;
        static List<Region> pingList;

        static void BuildPing()
        {
            var c = Store.Config;
            bool stale = c.PingTested == default || (DateTime.Now - c.PingTested).TotalMinutes > 10 || Ping.Regions.Exists(r => r.Ms < 0);
            if (!Ping.Testing && stale && Time.unscaledTime - lastAutoTest > 60f) { lastAutoTest = Time.unscaledTime; Ping.Test(); }
            pingVersion = Ping.Version;
            pingRowUpdaters.Clear();
            pingList = Ping.Regions;

            var split = Row0();
            split.style.alignItems = Align.FlexStart;
            body.Add(split);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.width = ListW; scroll.style.height = BodyH;
            split.Add(scroll);
            var list = scroll.contentContainer;
            PingRow(list, null);
            foreach (var r in Ping.Regions.OrderBy(r => r.Ms < 0 ? int.MaxValue : r.Ms).ThenBy(r => r.City)) PingRow(list, r);

            var pv = new VisualElement { pickingMode = PickingMode.Ignore };
            pv.style.width = PreviewW;
            pv.style.marginLeft = Gap;
            split.Add(pv);

            // the readout: what you're practising with
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.height = 300;
            box.style.backgroundColor = Row;
            box.style.alignItems = Align.Center;
            box.style.justifyContent = Justify.Center;
            pv.Add(box);
            var big = Row0();
            pgBars = Hud.SignalBars(64);
            pgBars.style.marginRight = 22;
            big.Add(pgBars);
            pgMs = Text(big, 110, Ink, true);
            pgMs.style.marginBottom = 0;
            box.Add(big);
            pgWhere = Text(box, 30, Ink, true);
            pgWhere.style.marginTop = 4;

            pgText = Text(pv, 20, Dim);
            pgText.style.whiteSpace = WhiteSpace.Normal;
            pgText.style.marginTop = 12;
            pgText.style.height = 110;

            // set it by hand: Puck's own ping slider from Settings, 0-300 ms
            var sliderRow = SettingRow(pv, "");
            sliderRow.Clear();
            pgSlider = new SliderInt();
            pgSlider.style.flexGrow = 1;
            sliderRow.Add(pgSlider);
            pgSlider.label = "SET IT YOURSELF (MS)";
            pgSlider.lowValue = 0; pgSlider.highValue = 300;
            pgSlider.showInputField = true;
            pgSlider.SetValueWithoutNotify(Lag.Ms);
            pgSlider.RegisterValueChangedCallback(e =>
            {
                int v = Mathf.Clamp(Mathf.RoundToInt(e.newValue / 5f) * 5, 0, 1000);
                if (v != e.newValue) pgSlider.SetValueWithoutNotify(v);
                SetPing(v, "");
            });

            var foot = Row0();
            foot.style.marginTop = 8;
            var again = SmallButton("TEST AGAIN", () => { if (!Ping.Testing) { Ping.Test(); Click(); } });
            again.name = "PingTestAgain";
            again.style.marginBottom = 0;
            foot.Add(again);
            pv.Add(foot);

            ShowPing();
        }

        /// <summary>A list row: a region (signal bars, city, continent, ping) or, for null, "no lag".</summary>
        static void PingRow(VisualElement list, Region r)
        {
            var row = Row0();
            row.pickingMode = PickingMode.Position;
            row.style.height = 50;
            row.style.marginBottom = 4;
            row.style.paddingLeft = 12; row.style.paddingRight = 14;
            var bars = Hud.SignalBars(22);
            bars.style.marginRight = 12;
            row.Add(bars);
            var name = Text(row, 22, Ink, true);
            name.text = r == null ? "NO LAG" : (r.City ?? "?").ToUpperInvariant();
            name.style.marginBottom = 0; name.style.marginRight = 8;
            var where = Text(row, 14, Dim, true);
            where.text = r == null ? "OFF" : Ping.Short(r.Continent);
            where.style.marginBottom = 0; where.style.flexGrow = 1;
            var ms = Text(row, 22, Ink, true);
            ms.style.marginBottom = 0;
            ms.style.unityTextAlign = TextAnchor.MiddleRight;

            bool hover = false;
            void Paint()
            {
                var c = Store.Config;
                bool on = r == null ? Lag.Ms <= 0 : PickedRegion() == r;
                int v = r == null ? 0 : r.Ms;
                row.style.backgroundColor = on ? Ink : hover ? new Color(0.31f, 0.31f, 0.31f) : Row;
                name.style.color = on ? Window : Ink;
                where.style.color = on ? Window : Dim;
                ms.text = r == null ? "0 MS" : v > 0 ? $"{v} MS" : Ping.Testing ? "..." : "NO ANSWER";
                ms.style.color = on ? Window : r == null ? Dim : Ping.Color(v);
                Hud.SetBars(bars, r == null ? 4 : Ping.Bars(v), on ? Window : r == null ? Dim : Ping.Color(v), on ? new Color(0.6f, 0.6f, 0.6f) : Input);
            }
            pingRowUpdaters.Add(Paint);
            Paint();
            row.RegisterCallback<PointerEnterEvent>(_ => { hover = true; Paint(); });
            row.RegisterCallback<PointerLeaveEvent>(_ => { hover = false; Paint(); });
            row.RegisterCallback<ClickEvent>(ev =>
            {
                ev.StopPropagation();
                Click();
                if (r == null) { SetPing(0, ""); return; }
                if (r.Ms <= 0) { Status($"NO ANSWER FROM {r.City.ToUpperInvariant()} YET. TEST AGAIN OR SET IT YOURSELF.", 4f, true); return; }
                SetPing(r.Ms, r.Id);
            });
            tiles.Add(row);
            list.Add(row);
        }

        /// <summary>The region whose ping is in use, or null: off, or changed since (here or in the game's Settings).</summary>
        static Region PickedRegion() => Ping.Regions.Find(r => r.Id == Store.Config.PingRegion && r.Ms > 0 && r.Ms == Lag.Ms);

        static void SetPing(int ms, string region)
        {
            var c = Store.Config;
            Lag.Set(ms);
            c.PingRegion = region;
            pingDirty = true;
            pgSlider?.SetValueWithoutNotify(ms);
            ShowPing();
        }

        /// <summary>The readout, the explanation and every row's highlight, from the config.</summary>
        static void ShowPing()
        {
            foreach (var u in pingRowUpdaters) u();
            if (pgMs == null) return;
            var c = Store.Config;
            int ms = Lag.Ms;
            var region = PickedRegion();
            Hud.SetBars(pgBars, ms <= 0 ? 0 : Ping.Bars(ms), Ping.Color(ms), Input);
            pgMs.text = ms <= 0 ? "OFF" : $"{ms} MS";
            pgMs.style.color = ms <= 0 ? Ink : Ping.Color(ms);
            pgWhere.text = ms <= 0 ? "NO LAG" : region != null ? $"{region.City} · {region.Continent}".ToUpperInvariant() : "SET BY HAND";
            string what = ms <= 0
                ? "Practice runs on your own PC, so your skater reacts the instant you press a key. Online it reacts one round trip later. Pick a region to practise with your real ping to it."
                : $"Your skater, stick and puck now react {ms} ms after you press or move{(region != null ? $", like on a {region.City} server" : "")}. Puck has no client-side prediction, so this is how it plays online. The camera still turns at once, as it does online.";
            var nm = Unity.Netcode.NetworkManager.Singleton;
            if (nm && nm.IsClient && !nm.IsServer)
            {
                var me = Runner.LocalPlayer();
                string real = me ? $"{me.Ping} ms" : "real";
                what = $"You're on someone else's server, so your ping here is already {real}. The simulation only runs in Practice.";
            }
            pgText.text = what;
        }

        static string PingHint()
        {
            var c = Store.Config;
            if (Ping.Testing) return $"TESTING YOUR PING TO EACH REGION  {Ping.Done}/{Math.Max(Ping.Done, Ping.Regions.Count)}";
            if (Ping.Problem != null) return Ping.Problem.ToUpperInvariant();
            if (c.PingTested == default) return "PRESS TEST AGAIN TO MEASURE YOUR PING TO EACH REGION";
            return $"TESTED {Ping.Regions.Count} REGIONS AT {c.PingTested:HH:mm}  ·  CLICK ONE TO PRACTISE WITH ITS PING  ·  ESC CLOSES";
        }

        static void TickPing()
        {
            if (Ping.Version == pingVersion) return;
            pingVersion = Ping.Version;
            hintText = PingHint();
            // a new region list or a finished test (re-sorted) rebuilds the list; while testing, rows update in place
            bool newList = !ReferenceEquals(pingList, Ping.Regions);
            bool dragging = pgSlider != null && pgSlider.HasPointerCapture(PointerId.mousePointerId);
            if ((newList || !Ping.Testing) && !dragging) Fill();
            else ShowPing();
        }

        static void SavePing()
        {
            if (!pingDirty) return;
            pingDirty = false;
            Store.SaveConfig();
        }

        // ---------- options (like Puck's Settings list) ----------

        sealed class KeyRow
        {
            public string Label;
            public Func<string> Get;
            public Action<string> Set;
            public KeyBindField Field;
            public Label Fallback;
        }

        static readonly List<KeyRow> rows = new List<KeyRow>();
        static KeyRow rebinding;
        static Button wipeButton;
        static float wipeArmedUntil;

        public static bool Rebinding => rebinding != null;

        static void BuildOptions()
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.height = BodyH;
            body.Add(scroll);
            var list = scroll.contentContainer;
            var c = Store.Config;

            Section(list, "KEYS");
            AddKey(list, "OPEN THIS MENU", () => c.MenuKey, v => c.MenuKey = v);
            AddKey(list, "RETRY / RESTART ROUND / BACK TO SPOT", () => c.RetryKey, v => c.RetryKey = v);
            AddKey(list, "NEXT DRILL / NEXT SPOT", () => c.NextKey, v => c.NextKey = v);
            AddKey(list, "SWITCH MENU TAB", () => c.ModeKey, v => c.ModeKey = v);
            AddKey(list, "SHOOTING: SHOW ME HOW", () => c.HelpKey, v => c.HelpKey = v);
            AddKey(list, "FREE SKATE: PUCK TO YOUR STICK", () => c.PuckKey, v => c.PuckKey = v);
            AddKey(list, "FREE SKATE: SET YOUR SPOT", () => c.SpotKey, v => c.SpotKey = v);

            Section(list, "TRAINING");
            AddToggle(list, "OPEN THIS MENU WHEN I JOIN PRACTICE", () => c.AutoOpenMenu, v => c.AutoOpenMenu = v);
            AddToggle(list, $"SHOW \"PRESS {c.MenuKey}\" WHEN I JOIN A SERVER", () => c.JoinHint, v => c.JoinHint = v);
            AddToggle(list, "SHOW THE TRAINING HUD", () => c.ShowPanel, v => c.ShowPanel = v);
            AddToggle(list, "DRILLS: RACE A GHOST OF MY BEST RUN", () => c.Ghost, v => c.Ghost = v);
            AddToggle(list, "SHOOTING: EXAMPLE ON FROM THE START", () => c.ExampleByDefault, v => c.ExampleByDefault = v);
            AddToggle(list, "POST RESULTS IN CHAT", () => c.ResultsInChat, v => c.ResultsInChat = v);

            Section(list, "RINK AND PROGRESS");
            var buttons = Row0();
            buttons.style.flexWrap = Wrap.Wrap;
            buttons.Add(SmallButton("USE THE OTHER NET", () => { Modes.Flip(); Status("SWITCHED TO THE OTHER NET"); }));
            buttons.Add(SmallButton("RESET KEYS", () =>
            {
                var d = new Config();
                c.MenuKey = d.MenuKey; c.RetryKey = d.RetryKey; c.NextKey = d.NextKey; c.ModeKey = d.ModeKey; c.HelpKey = d.HelpKey;
                c.PuckKey = d.PuckKey; c.SpotKey = d.SpotKey;
                Store.SaveConfig(); Fill(); Status("KEYS RESET");
            }));
            wipeButton = SmallButton("RESET MEDALS AND BEST TIMES", () =>
            {
                if (Time.unscaledTime > wipeArmedUntil) { wipeArmedUntil = Time.unscaledTime + 4f; wipeButton.text = "CLICK AGAIN TO WIPE EVERYTHING"; wipeButton.style.backgroundColor = Danger; return; }
                wipeArmedUntil = 0; Store.ResetAll(); Fill(); Status("MEDALS AND BEST TIMES WIPED");
            });
            buttons.Add(wipeButton);
            list.Add(buttons);

            Section(list, "COURSE EDITOR CONTROLS");
            foreach (var (action, shortcut) in new[] {
                ("PICK A PIECE", "Number keys"),
                ("PLACE A ROW", "Drag a wall, cone or tire"),
                ("SELECT MULTIPLE", "Shift+click or drag a box"),
                ("ROTATE RIGHT / LEFT", "R / Shift+R"),
                ("EDIT PARAMETERS", "P"),
                ("CHANGE SHOT OR STAGE", "Page Up / Page Down"),
                ("PAN", "Right-drag, Space+drag or WASD"),
                ("ORBIT", "Middle-drag or Q / E"),
                ("ZOOM", "Scroll"),
                ("FRAME SELECTION / RESET VIEW", "F / Home"),
                ("CANCEL", "Right-click or Esc") })
            {
                var label = Text(SettingRow(list, action), 24, Dim, true);
                label.text = shortcut;
                label.style.marginBottom = 0;
            }
        }

        static void Section(VisualElement list, string text)
        {
            var l = Text(list, 24, Ink, true);
            l.text = text;
            l.style.marginTop = list.childCount > 1 ? 14 : 0;
            l.style.marginBottom = 6;
        }

        static void AddKey(VisualElement list, string label, Func<string> get, Action<string> set)
        {
            var row = new KeyRow { Label = label, Get = get, Set = set };
            if (tplKey)
            {
                var tc = tplKey.Instantiate();
                tc.style.marginBottom = 4;
                var field = tc.Q<KeyBindField>();
                if (field != null)
                {
                    row.Field = field;
                    list.Add(tc);   // attach first: the field finds its own parts on attach
                    var dropdown = tc.Q<VisualElement>("InteractionDropdownField");
                    if (dropdown != null) dropdown.style.display = DisplayStyle.None;
                    var tf = tc.Q<TextField>("PathTextField");
                    if (tf != null) { tf.isReadOnly = true; tf.focusable = false; }
                    field.Label = label;
                    field.Path = KeyText(get());
                    field.Click = () => BeginRebind(row);
                    rows.Add(row);
                    return;
                }
            }
            // look-alike: grey row, label left, dark key box right
            var r = SettingRow(list, label);
            var key = Text(r, 24, Ink, true);
            key.style.backgroundColor = Input;
            key.style.width = 220; key.style.height = 36;
            key.style.unityTextAlign = TextAnchor.MiddleCenter;
            key.style.marginBottom = 0;
            key.pickingMode = PickingMode.Position;
            key.text = KeyText(get());
            key.RegisterCallback<ClickEvent>(_ => BeginRebind(row));
            row.Fallback = key;
            rows.Add(row);
        }

        static void AddToggle(VisualElement list, string label, Func<bool> get, Action<bool> set)
        {
            Toggle t = null;
            if (tplToggle)
            {
                var tc = tplToggle.Instantiate();
                tc.style.marginBottom = 4;
                t = tc.Q<Toggle>();
                if (t != null) list.Add(tc);
            }
            if (t == null)
            {
                var r = SettingRow(list, label);
                t = new Toggle();
                r.Add(t);
            }
            else t.label = label;
            t.SetValueWithoutNotify(get());
            t.RegisterValueChangedCallback(e => { set(e.newValue); Store.SaveConfig(); Click(); });
        }

        static VisualElement SettingRow(VisualElement list, string label)
        {
            var r = Row0();
            r.style.backgroundColor = Row;
            r.style.height = 48;
            r.style.paddingLeft = 10; r.style.paddingRight = 10;
            r.style.marginBottom = 4;
            var l = Text(r, 24, Ink, true);
            l.text = label;
            l.style.flexGrow = 1;
            l.style.marginBottom = 0;
            list.Add(r);
            return r;
        }

        internal static Button SmallButton(string text, Action onClick)
        {
            var b = new Button(onClick) { text = text };
            b.AddToClassList("button");
            b.style.height = 44; b.style.fontSize = 22;
            b.style.width = StyleKeyword.Auto; b.style.flexShrink = 0;   // the game's .button is fixed-width
            b.style.paddingLeft = 12; b.style.paddingRight = 12;
            b.style.marginRight = 6; b.style.marginLeft = 0; b.style.marginBottom = 6;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            NoBorder(b);
            return b;
        }

        internal static void Status(string text, float seconds = 4f, bool bad = false)
        {
            statusUntil = Time.unscaledTime + seconds;
            statusText = text;
            statusBad = bad;
            ShowFooter();
        }

        /// <summary>Called every frame (from the HUD tick): expire the status line and the armed wipe button.</summary>
        public static void Tick()
        {
            if (rateAt >= 0f && Time.unscaledTime >= rateAt && !IsOpen && !Hud.BannerShowing) OpenRate();
            if (!IsOpen) return;
            if (Tab == MenuTab.Ping) TickPing();
            ShowFooter();
            if (wipeButton != null && wipeArmedUntil > 0 && Time.unscaledTime > wipeArmedUntil)
            {
                wipeArmedUntil = 0;
                wipeButton.text = "RESET MEDALS AND BEST TIMES";
                wipeButton.style.backgroundColor = StyleKeyword.Null;
            }
        }

        // ---------- "if you like it, rate it" (once ever, after the first shooting gold) ----------

        static float rateAt = -1f;

        public static bool RateOpen { get; private set; }
        internal static bool RatePending => rateAt >= 0f;

        public static void RequestRate(float delay)
        {
            if (Store.Config.RatingAsked || rateAt >= 0f) return;
            rateAt = Time.unscaledTime + delay;
        }

        static void OpenRate()
        {
            if (view == null) return;   // stays pending until there's a UI
            rateAt = -1f;
            Store.Config.RatingAsked = true;   // asked once, whatever they pick
            Store.SaveConfig();
            Show(rateWindow);
            RateOpen = true;
            IsOpen = true;
        }

        static void BuildRate()
        {
            var win = GameWindow("FIRST GOLD!", 640, out var content);
            rateWindow = win;
            var mt = Hud.Embedded("icons/military_tech.png");
            if (mt) win.HeaderIcon = new StyleBackground(mt);

            var body = Text(content, 22, Ink);
            body.text = $"If you're enjoying {Pack.Title}, a thumbs up on its Workshop page helps other players find it.";
            body.style.whiteSpace = WhiteSpace.Normal;
            var note = Text(content, 16, Dim, true);
            note.text = "WE'LL ONLY ASK THIS ONCE.";
            note.style.marginTop = 8;

            var buttons = Row0();
            buttons.style.marginTop = 16;
            buttons.style.justifyContent = Justify.FlexEnd;
            var later = SmallButton("NOT NOW", Close);
            later.name = "RateLater";
            later.style.marginBottom = 0;
            buttons.Add(later);
            var rate = SmallButton("RATE IT", () => { OpenWorkshop(); Close(); });
            rate.name = "RateIt";
            rate.style.backgroundColor = Ink; rate.style.color = Window;
            rate.style.marginRight = 0; rate.style.marginBottom = 0;
            var up = new VisualElement { pickingMode = PickingMode.Ignore };
            up.style.width = 24; up.style.height = 24; up.style.marginRight = 8;
            var tu = Hud.Embedded("icons/thumb_up.png");
            if (tu) up.style.backgroundImage = new StyleBackground(tu);
            up.style.unityBackgroundImageTintColor = Window;
            rate.text = "";   // a Button draws its own text over children: use icon + label instead
            rate.style.flexDirection = FlexDirection.Row;
            rate.style.alignItems = Align.Center;
            rate.Add(up);
            var rl = Text(rate, 22, Window, true);
            rl.text = "RATE IT";
            rl.style.marginBottom = 0;
            buttons.Add(rate);
            content.Add(buttons);
        }

        /// <summary>The Workshop page in the Steam overlay (where the thumbs up is), or the browser if the overlay is off.</summary>
        static void OpenWorkshop()
        {
            try
            {
                if (Steamworks.SteamUtils.IsOverlayEnabled())
                {
                    Steamworks.SteamFriends.ActivateGameOverlayToWebPage(Pack.WorkshopUrl);
                    return;
                }
            }
            catch (Exception e) { Debug.LogWarning("[PuckControl] overlay: " + e.Message); }
            Application.OpenURL(Pack.WorkshopUrl);
        }

        // ---------- rebinding ----------

        static void BeginRebind(KeyRow row)
        {
            CancelRebind();
            rebinding = row;
            SetKeyText(row, "PRESS A KEY");
            Status($"PRESS A KEY FOR {row.Label}. ESC CANCELS.", 999f);
            Click();
        }

        public static void CancelRebind()
        {
            if (rebinding == null) return;
            SetKeyText(rebinding, KeyText(rebinding.Get()));
            rebinding = null;
            Status("", 0f);
        }

        static void SetKeyText(KeyRow row, string text)
        {
            if (row.Field != null) row.Field.Path = text;
            if (row.Fallback != null) row.Fallback.text = text;
        }

        /// <summary>While waiting for a key: takes it (true = the keyboard was ours this frame).</summary>
        public static bool PollRebind(Keyboard kb)
        {
            if (rebinding == null) return false;
            foreach (var k in kb.allKeys)
            {
                if (k == null || !k.wasPressedThisFrame) continue;
                if (k.keyCode == Key.Escape) { CancelRebind(); return true; }
                string name = KeyName(k);
                if (k.keyCode >= Key.Digit1 && k.keyCode <= Key.Digit0 || k.keyCode >= Key.Numpad0 && k.keyCode <= Key.Numpad9)
                { Status($"NUMBER KEYS PICK FROM THE MENU. TRY ANOTHER KEY FOR {rebinding.Label}.", 999f, true); return true; }
                string game = GameUse(k);
                if (game != null) { Status($"{KeyText(name)} IS PUCK'S {game} KEY. TRY ANOTHER.", 999f, true); return true; }
                var row = rebinding;
                KeyRow other = rows.Find(o => o != row && string.Equals(o.Get(), name, StringComparison.OrdinalIgnoreCase));
                if (other != null) other.Set(row.Get());
                row.Set(name);
                Store.SaveConfig();
                rebinding = null;
                Fill();
                Status(other != null ? $"{KeyText(name)} SET. {other.Label} IS NOW {KeyText(other.Get())}." : $"{KeyText(name)} SET.");
                Click();
                return true;
            }
            return true;   // swallow the keyboard while waiting
        }

        /// <summary>Letters as the layout shows them (so AZERTY etc. match what `Pressed` looks up), the rest by key name.</summary>
        static string KeyName(KeyControl k)
        {
            string dn = k.displayName;
            if (!string.IsNullOrEmpty(dn) && dn.Length == 1 && char.IsLetter(dn[0])) return dn.ToUpperInvariant();
            return k.keyCode.ToString();
        }

        static string KeyText(string key) => string.IsNullOrEmpty(key) ? "-" : key.ToUpperInvariant();

        static List<(string name, InputAction action)> gameActions;

        /// <summary>Which of Puck's own actions uses this key, ignoring its F-key debug binds (F6 is one, and ours).</summary>
        static string GameUse(KeyControl k)
        {
            if (gameActions == null)
            {
                gameActions = new List<(string, InputAction)>();
                foreach (var f in typeof(InputManager).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(InputAction) || f.Name.StartsWith("Debug") || f.Name.StartsWith("Point") || f.Name.StartsWith("Click")) continue;
                    gameActions.Add((Pretty(f.Name), f.GetValue(null) as InputAction));
                }
            }
            foreach (var (name, action) in gameActions)
            {
                if (action == null) continue;
                foreach (var c in action.controls) if (c == k) return name;
            }
            return null;
        }

        static string Pretty(string field)
        {
            if (field.EndsWith("Action")) field = field.Substring(0, field.Length - 6);
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < field.Length; i++)
            {
                if (i > 0 && char.IsUpper(field[i]) && !char.IsUpper(field[i - 1])) sb.Append(' ');
                sb.Append(char.ToUpperInvariant(field[i]));
            }
            return sb.ToString();
        }

        // ---------- helpers ----------

        /// <summary>The preview image embedded in the DLL (assets/thumbs, rendered headless by tools/make-thumbs.sh).</summary>
        static Texture2D Thumb(string id) => Hud.Embedded("thumbs/" + id + ".jpg");

        internal static VisualElement Row0()
        {
            var r = new VisualElement { pickingMode = PickingMode.Ignore };
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            return r;
        }

        internal static Label Text(VisualElement parent, int size, Color c, bool bold = false)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = c;
            l.style.marginTop = 0; l.style.marginBottom = 2; l.style.marginLeft = 0; l.style.marginRight = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            parent.Add(l);
            return l;
        }

        static void Border(VisualElement e, float w, Color c)
        {
            e.style.borderTopWidth = w; e.style.borderBottomWidth = w; e.style.borderLeftWidth = w; e.style.borderRightWidth = w;
            e.style.borderTopColor = c; e.style.borderBottomColor = c; e.style.borderLeftColor = c; e.style.borderRightColor = c;
        }

        internal static void NoBorder(VisualElement e)
        {
            e.style.borderTopWidth = 0; e.style.borderBottomWidth = 0; e.style.borderLeftWidth = 0; e.style.borderRightWidth = 0;
        }

        internal static void Click()
        {
            EventManager.Trigger(new UISoundPlayRequested(UISound.Click));
        }
    }
}
