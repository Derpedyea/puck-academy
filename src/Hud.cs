// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace PuckControl
{
    /// <summary>
    /// The training HUD, spread out the way sports games do it (refs: Tony Hawk's Pro Skater 1+2 / 3+4 goals and
    /// tutorials, Wii Sports baseball, Link's Crossbow Training on gameuidatabase.com):
    /// top centre = what to do, a big clock, the medal you're on pace for and icon counters; right = a tip card;
    /// bottom centre = key prompts. Reading matter (objective, tip, keys) only shows while you wait on the spot,
    /// so a running rep is just clock + counters. Icons: Material Symbols (the family Puck's own UI uses) plus a
    /// gate and a cone drawn to match the markers on the ice. The F6 menu is in Menu.cs.
    /// </summary>
    internal static class Hud
    {
        static VisualElement host, top, objectiveBox, targetRow, chipsRow, pips, tipCard, prompts, banner, lag, lagBars;
        static Label lagText;
        static int lagShown = -1;
        static Label caption, objective, timer, split, targetText, tipHead, tipText, bannerTitle, bannerSub;
        static VisualElement timerIcon, targetIcon;
        static float bannerUntil, bannerLength;
        static float pulseUntil;

        /// <summary>Brief highlight of the dribble counter on each counted dribble.</summary>
        public static void Pulse() => pulseUntil = Time.unscaledTime + 0.18f;

        // Puck's palette (its Settings window) + marker colours from the ice.
        static readonly Color Ink = Color.white;
        static readonly Color Dim = new Color(0.78f, 0.78f, 0.78f);
        static readonly Color Bg = new Color(0.196f, 0.196f, 0.196f, 0.88f);
        static readonly Color Bad = new Color(1f, 0.45f, 0.4f);
        static readonly Color Good = new Color(0.35f, 1f, 0.55f);
        static readonly Color GateGreen = new Color(0.3f, 0.95f, 0.45f);
        static readonly Color ConeRed = new Color(0.95f, 0.2f, 0.12f);
        static readonly Color TipBlue = new Color(0.6f, 0.85f, 1f);

        public static Color MedalColor(Medal m) => m switch
        {
            Medal.Gold => new Color(1f, 0.8f, 0.2f),
            Medal.Silver => new Color(0.78f, 0.82f, 0.88f),
            Medal.Bronze => new Color(0.82f, 0.52f, 0.28f),
            _ => new Color(0.4f, 0.4f, 0.4f),
        };

        // ---------- embedded images ----------

        static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();

        /// <summary>An image embedded in the DLL ("icons/timer.png", "thumbs/snake.jpg"); null if missing.</summary>
        public static Texture2D Embedded(string path)
        {
            if (textures.TryGetValue(path, out var t)) return t;
            try
            {
                using (var s = typeof(Hud).Assembly.GetManifestResourceStream(path))
                {
                    if (s != null)
                    {
                        var ms = new MemoryStream();
                        s.CopyTo(ms);
                        t = new Texture2D(2, 2, path.EndsWith(".png") ? TextureFormat.RGBA32 : TextureFormat.RGB24, false)
                            { name = "pc_" + path, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                        if (!t.LoadImage(ms.ToArray())) t = null;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[PuckControl] image " + path + ": " + e.Message); t = null; }
            textures[path] = t;
            return t;
        }

        /// <summary>A white icon tinted `c`.</summary>
        internal static VisualElement Icon(string name, float size, Color c)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.width = size; e.style.height = size;
            e.style.flexShrink = 0;
            var tex = Embedded("icons/" + name + ".png");
            if (tex) e.style.backgroundImage = new StyleBackground(tex);
            e.style.unityBackgroundImageTintColor = c;
            return e;
        }

        static void SetIcon(VisualElement e, string name, Color c)
        {
            var tex = Embedded("icons/" + name + ".png");
            e.style.backgroundImage = tex ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
            e.style.unityBackgroundImageTintColor = c;
        }

        // ---------- building ----------

        static VisualElement Root()
        {
            var ui = Game.The<UIManager>();
            return ui ? ui.RootVisualElement : null;
        }

        /// <summary>Our layer in the game's UI (HUD, banner, menu), built on first use.</summary>
        public static VisualElement Host() => Ensure() ? host : null;

        static bool Ensure()
        {
            var root = Root();
            if (root == null) return false;
            var dim = root.Q("SceneDim");   // under the game's windows and ours, over nothing but the rink
            var layer = dim != null ? dim.parent : root;
            if (host != null && host.parent == layer) return true;
            host?.RemoveFromHierarchy();
            host = new VisualElement { name = "PuckControlHud", pickingMode = PickingMode.Ignore };
            host.style.position = Position.Absolute;
            host.style.left = 0; host.style.right = 0; host.style.top = 0; host.style.bottom = 0;
            if (dim != null) layer.Insert(layer.IndexOf(dim), host); else layer.Add(host);
            BuildTop(); BuildTip(); BuildPrompts(); BuildBanner(); BuildLag();
            HideHud();
            return true;
        }

        static Label Text(VisualElement parent, int size, Color c, bool bold = false)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = c;
            l.style.marginTop = 0; l.style.marginBottom = 0; l.style.marginLeft = 0; l.style.marginRight = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            parent?.Add(l);
            return l;
        }

        static VisualElement Box(float padX, float padY)
        {
            var b = new VisualElement { pickingMode = PickingMode.Ignore };
            b.style.backgroundColor = Bg;
            b.style.paddingLeft = padX; b.style.paddingRight = padX; b.style.paddingTop = padY; b.style.paddingBottom = padY;
            return b;
        }

        static VisualElement Row(VisualElement parent = null)
        {
            var r = new VisualElement { pickingMode = PickingMode.Ignore };
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            parent?.Add(r);
            return r;
        }

        static void BuildTop()
        {
            top = new VisualElement { pickingMode = PickingMode.Ignore };
            top.style.position = Position.Absolute;
            top.style.left = 0; top.style.right = 0; top.style.top = new Length(3, LengthUnit.Percent);
            top.style.alignItems = Align.Center;

            // what to do (only while waiting on the spot)
            objectiveBox = Box(18, 8);
            objectiveBox.style.alignItems = Align.Center;
            objectiveBox.style.maxWidth = 900;
            objectiveBox.style.marginBottom = 6;
            caption = Text(objectiveBox, 16, Dim, true);
            objective = Text(objectiveBox, 24, Ink, true);
            objective.style.whiteSpace = WhiteSpace.Normal;
            objective.style.unityTextAlign = TextAnchor.MiddleCenter;
            top.Add(objectiveBox);

            // the clock
            var clock = Box(16, 4);
            clock.style.flexDirection = FlexDirection.Row;
            clock.style.alignItems = Align.Center;
            timerIcon = Icon("timer", 40, Ink);
            timerIcon.style.marginRight = 8;
            clock.Add(timerIcon);
            timer = Text(clock, 60, Ink, true);
            split = Text(clock, 30, Ink, true);   // vs your ghost, at the last gate
            split.style.marginLeft = 14;
            top.Add(clock);

            // the medal you're on pace for / the shot squares
            targetRow = Box(12, 4);
            targetRow.style.flexDirection = FlexDirection.Row;
            targetRow.style.alignItems = Align.Center;
            targetRow.style.marginTop = 4;
            targetIcon = Icon("military_tech", 26, MedalColor(Medal.Gold));
            targetIcon.style.marginRight = 6;
            targetRow.Add(targetIcon);
            targetText = Text(targetRow, 20, Ink, true);
            top.Add(targetRow);

            pips = Row(top);
            pips.style.marginTop = 6;

            chipsRow = Row(top);
            chipsRow.style.marginTop = 6;

            host.Add(top);
        }

        static void BuildTip()
        {
            tipCard = Box(16, 12);
            tipCard.style.position = Position.Absolute;
            tipCard.style.right = 24; tipCard.style.top = new Length(30, LengthUnit.Percent);
            tipCard.style.width = 360;
            var head = Row(tipCard);
            head.Add(Icon("lightbulb", 24, TipBlue));
            tipHead = Text(head, 18, TipBlue, true);
            tipHead.style.marginLeft = 6;
            tipText = Text(tipCard, 18, Ink);
            tipText.style.whiteSpace = WhiteSpace.Normal;
            tipText.style.marginTop = 6;
            host.Add(tipCard);
        }

        static void BuildPrompts()
        {
            prompts = Row();
            prompts.style.position = Position.Absolute;
            prompts.style.left = 0; prompts.style.right = 0; prompts.style.bottom = new Length(5, LengthUnit.Percent);
            prompts.style.justifyContent = Justify.Center;
            host.Add(prompts);
        }

        static void BuildBanner()
        {
            banner = new VisualElement { pickingMode = PickingMode.Ignore };
            banner.style.position = Position.Absolute;
            banner.style.left = 0; banner.style.right = 0;
            banner.style.top = new Length(36, LengthUnit.Percent);
            banner.style.alignItems = Align.Center;
            var box = Box(32, 12);
            box.style.alignItems = Align.Center;
            bannerTitle = Text(box, 56, Ink, true);
            bannerSub = Text(box, 22, Dim, true);
            bannerSub.style.unityTextAlign = TextAnchor.MiddleCenter;
            banner.Add(box);
            banner.style.display = DisplayStyle.None;
            host.Add(banner);
        }

        /// <summary>Top left, whenever the ping simulation is on: so it's never left on by accident.</summary>
        static void BuildLag()
        {
            lag = Box(10, 4);
            lag.style.position = Position.Absolute;
            lag.style.left = new Length(1.5f, LengthUnit.Percent); lag.style.top = new Length(3, LengthUnit.Percent);
            lag.style.flexDirection = FlexDirection.Row;
            lag.style.alignItems = Align.Center;
            lagBars = SignalBars(20);
            lagBars.style.marginRight = 8;
            lag.Add(lagBars);
            lagText = Text(lag, 20, Ink, true);
            lag.style.display = DisplayStyle.None;
            host.Add(lag);
            lagShown = -1;
        }

        static void TickLag()
        {
            bool on = (Lag.Active || Lag.TestShowChip && Lag.Ms > 0) && !Menu.IsOpen && !Builder.IsOpen;
            if (!on) { if (lag != null) lag.style.display = DisplayStyle.None; return; }
            if (!Ensure()) return;
            lag.style.display = DisplayStyle.Flex;
            int ms = Lag.Ms;
            if (ms == lagShown) return;
            lagShown = ms;
            lagText.text = $"{ms} MS SIMULATED";
            SetBars(lagBars, Ping.Bars(ms), Ping.Color(ms), new Color(0.4f, 0.4f, 0.4f));
        }

        /// <summary>Four rising bars, like a phone's signal icon (filled by SetBars).</summary>
        public static VisualElement SignalBars(float height)
        {
            var e = Row();
            e.style.alignItems = Align.FlexEnd;
            e.style.height = height; e.style.width = height * 1.05f;
            e.style.flexShrink = 0;
            float w = height * 0.2f;
            for (int i = 0; i < 4; i++)
            {
                var b = new VisualElement { pickingMode = PickingMode.Ignore };
                b.style.width = w; b.style.height = height * (0.35f + 0.65f * i / 3f);
                b.style.marginRight = i < 3 ? height * 0.083f : 0;
                e.Add(b);
            }
            return e;
        }

        public static void SetBars(VisualElement bars, int lit, Color on, Color off)
        {
            for (int i = 0; i < bars.childCount; i++) bars[i].style.backgroundColor = i < lit ? on : off;
        }

        // ---------- pieces filled each frame ----------

        /// <summary>Icon + value, like the THPS "2/3" counter.</summary>
        static void Chip(string icon, Color iconColor, string text, Color textColor)
        {
            var c = Box(10, 4);
            c.style.flexDirection = FlexDirection.Row;
            c.style.alignItems = Align.Center;
            c.style.marginLeft = 3; c.style.marginRight = 3;
            var i = Icon(icon, 26, iconColor);
            i.style.marginRight = 6;
            c.Add(i);
            Text(c, 22, textColor, true).text = text;
            chipsRow.Add(c);
        }

        /// <summary>A key cap and what it does, like the console button prompts.</summary>
        static void Prompt(string key, string what) => Prompt(KeyCap(key), what);

        static void Prompt(VisualElement cap, string what)
        {
            var p = Box(10, 6);
            p.style.flexDirection = FlexDirection.Row;
            p.style.alignItems = Align.Center;
            p.style.marginLeft = 4; p.style.marginRight = 4;
            cap.style.marginRight = 8;
            p.Add(cap);
            Text(p, 18, Ink, true).text = what.ToUpperInvariant();
            prompts.Add(p);
        }

        /// <summary>The game's own key (or mouse button) drawing for one of our keys.</summary>
        public static VisualElement KeyCap(string key) => new UI.ControlGlyph { Glyph = Glyph(key) };

        static InputGlyph Glyph(string key)
        {
            if (string.IsNullOrEmpty(key)) return InputGlyph.Key("-");
            // one character is already what's on the key; longer names are Key enum values ("F6", "LeftShift")
            if (key.Length > 1 && Keyboard.current != null && Enum.TryParse<Key>(key, true, out var k) && k != Key.None)
                return InputGlyphUtils.GetGlyph("<Keyboard>/" + Keyboard.current[k].name);
            return InputGlyph.Key(key.ToUpperInvariant());
        }

        static string promptKey;

        static void SetPrompts(string signature, Action fill)
        {
            if (promptKey == signature) return;   // rebuild only when it changes
            promptKey = signature;
            prompts.Clear();
            fill?.Invoke();
        }

        /// <summary>Your Move Forward key (the last of its glyphs: a bind can start with a modifier).</summary>
        static VisualElement ForwardCap()
        {
            var g = InputGlyphUtils.GetGlyphs("Move Forward");
            return new UI.ControlGlyph { Glyph = g.Count > 0 ? g[g.Count - 1] : InputGlyph.Key("W") };
        }

        // ---------- banner ----------

        public static void ShowBanner(string t, string sub, float seconds, Color? color = null)
        {
            if (!Ensure()) return;
            bannerTitle.text = t.ToUpperInvariant();
            bannerTitle.style.color = color ?? Ink;
            bannerSub.text = sub;
            bannerSub.style.display = string.IsNullOrEmpty(sub) ? DisplayStyle.None : DisplayStyle.Flex;
            bannerUntil = Time.unscaledTime + seconds;
            bannerLength = seconds;
        }

        public static bool BannerShowing => Time.unscaledTime < bannerUntil;

        public static void ClearBanner()
        {
            bannerUntil = 0f;
            if (banner != null) banner.style.display = DisplayStyle.None;
        }

        public static void Hide()
        {
            HideHud();
            ClearBanner();
        }

        static void HideHud()
        {
            if (top == null) return;
            top.style.display = DisplayStyle.None;
            tipCard.style.display = DisplayStyle.None;
            prompts.style.display = DisplayStyle.None;
        }

        static void Show(VisualElement e, bool on) => e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;

        // ---------- per frame ----------

        /// <summary>Called every frame by the mod behaviour.</summary>
        public static void Tick()
        {
            Menu.Tick();
            TickLag();
            var run = View.Drills;
            var shooter = View.Shooting;
            bool shooting = shooter.State != RunState.Idle && shooter.Setup != null;
            bool drilling = !shooting && run.State != RunState.Idle && run.Layout != null;
            bool free = !shooting && !drilling && View.Free.Active;
            if (!Store.Config.ShowPanel || (!shooting && !drilling && !free) || Menu.IsOpen || Builder.IsOpen)
            {
                HideHud();
                TickBanner();
                return;
            }
            if (!Ensure()) return;
            if (free) TickFree();
            else
            {
                top.style.display = DisplayStyle.Flex;
                if (shooting) TickShooting(shooter); else TickDrill(run);
            }
            TickBanner();
        }

        /// <summary>Free skate: no clock or goal, just the practice keys along the bottom.</summary>
        static void TickFree()
        {
            var c = Store.Config;
            top.style.display = DisplayStyle.None;
            tipCard.style.display = DisplayStyle.None;
            Show(prompts, true);
            SetPrompts($"f|{c.PuckKey}|{c.RetryKey}|{c.SpotKey}|{c.MenuKey}", () =>
            {
                Prompt(c.PuckKey, "Puck to stick");
                Prompt(c.RetryKey, "Back to spot");
                Prompt(c.SpotKey, "Set spot");
                Prompt(c.MenuKey, "Menu");
            });
        }

        static void TickDrill(DrillView run)
        {
            var d = run.Drill; var l = run.Layout;
            bool waiting = run.State == RunState.Ready;
            var c = Store.Config;

            Show(objectiveBox, waiting);
            bool course = d.Course != null;
            caption.text = course ? d.Name.ToUpperInvariant() : $"{run.DrillIndex + 1}/{Pack.Drills.Count}  ·  {d.Name.ToUpperInvariant()}";
            var stage = d.Course?.Stage;
            objective.text = course && stage == null ? "" : d.Objective;
            Show(objective, !course || stage != null);

            float left = stage == null ? 0 : Mathf.Max(0, stage.Time - (waiting ? 0 : run.Elapsed));
            timer.text = stage != null ? left.ToString("0.0") : waiting ? "0.0" : run.Elapsed.ToString("0.0");
            timer.style.color = stage != null && left < 3 && !waiting ? Bad : Ink;
            float? sp = run.State == RunState.Running && c.Ghost ? run.Split : null;
            Show(split, sp.HasValue);
            if (sp.HasValue) { split.text = (sp.Value <= 0f ? "-" : "+") + Mathf.Abs(sp.Value).ToString("0.0"); split.style.color = sp.Value <= 0f ? Good : Bad; }

            // the medal still in reach: gold needs no cones hit and the gold time
            float t = waiting ? 0f : run.Elapsed;
            Medal pace = run.ConesHit == 0 && t <= d.Gold ? Medal.Gold : t <= d.Silver ? Medal.Silver : Medal.Bronze;
            Show(targetRow, stage != null || d.Gold > 0f);   // a course nobody finished yet has no medal times
            SetIcon(targetIcon, "military_tech", MedalColor(pace));
            targetText.text = pace == Medal.Gold ? $"GOLD UNDER {d.Gold:0.#}s" : pace == Medal.Silver ? $"SILVER UNDER {d.Silver:0.#}s" : "FINISH FOR BRONZE";
            if (stage != null)
            {
                SetIcon(targetIcon, "timer", Ink);
                targetText.text = $"STAGE {d.Course.StageIndex + 1}/{d.Course.Shots.Count}   ·   REP {run.Rep + 1}/{stage.Reps}";
            }
            Show(pips, false);

            chipsRow.Clear();
            if (l.Gates.Count > 0 && (!course || l.Steps > 0)) Chip("gate", GateGreen, course ? $"{(run.GatesPassed < l.Gates.Count ? l.Gates[run.GatesPassed].Step : l.Steps)}/{l.Steps}" : $"{run.GatesPassed}/{l.Gates.Count}", Ink);
            if (l.Dribbles > 0) Chip("swap_horiz", Ink, $"{run.Dribbles}/{l.Dribbles}", Time.unscaledTime < pulseUntil ? Good : Ink);
            if (l.Cones.Count > 0) Chip("cone", ConeRed, stage?.ConeLimit >= 0 ? $"{run.ConesHit}/{stage.ConeLimit}" : run.ConesHit.ToString(), run.ConesHit > 0 ? Bad : Ink);
            if (stage != null && run.GatesPassed < l.Gates.Count && l.Gates[run.GatesPassed].ReturnSpeed > 0)
                Chip("sports_hockey", Good, run.Receiving ? "RECEIVE" : "PASS TO BLUE", Good);
            else if (l.FinishInNet)
            {
                bool now = run.GatesPassed >= l.Gates.Count && run.Dribbles >= l.Dribbles;
                Chip("sports_hockey", now ? Good : Dim, now ? "SCORE IT" : "THEN SCORE", now ? Good : Dim);
            }

            Show(tipCard, waiting && !string.IsNullOrEmpty(d.Tip));
            tipHead.text = "TIP";
            tipText.text = d.Tip;

            Show(prompts, waiting);
            if (waiting)
                SetPrompts($"d|{course}|{View.Testing != null}|{c.RetryKey}|{c.NextKey}|{c.MenuKey}", () =>
                {
                    Prompt(ForwardCap(), "Skate to start");
                    Prompt(c.RetryKey, "Retry");
                    if (!course) Prompt(c.NextKey, "Next drill");
                    Prompt(c.MenuKey, View.Testing != null ? "Back to builder" : "Menu");
                });
        }

        static void TickShooting(ShotView s)
        {
            var shot = s.Shot; var spot = s.Spot ?? shot;
            bool waiting = s.State == RunState.Ready, pack = s.Pack != null, test = View.Testing != null;
            var c = Store.Config;

            Show(objectiveBox, waiting);
            int round = s.Round, shotNo = pack ? s.PackShot + 1 : Mathf.Min(s.ShotNo + (s.State == RunState.Result ? 0 : 1), round);
            string name = s.Repeating ? "Practice" : shot == spot ? shot.Name : $"{shot.Name}: {spot.Name}";
            caption.text = name.ToUpperInvariant() + $"  ·  SHOT {shotNo}/{round}";
            objective.text = pack ? s.Setup.FeedCue : spot.Objective;
            Show(objective, true);

            float left = s.TimeLeft;
            timer.text = waiting ? $"{s.Setup.TimeLimit:0.0}" : Mathf.Max(0f, left).ToString("0.0");
            timer.style.color = s.State == RunState.Running && left < 1f ? Bad : Ink;
            Show(split, false);

            // medal in reach with the shots left
            int remaining = round - s.ShotNo;
            int best = s.Goals + remaining;
            Medal pace = Shots.MedalFor(best, round);
            int need = Shots.Need(pace, round);
            Show(targetRow, pace != Medal.None && !test && !s.Repeating);
            SetIcon(targetIcon, "military_tech", MedalColor(pace));
            targetText.text = $"{s.Goals}/{need} GOALS FOR {pace.ToString().ToUpperInvariant()}";

            // one square per shot: green goal, red miss, white outline = this one
            Show(pips, true);
            pips.Clear();
            for (int i = 0; i < round; i++)
            {
                var p = new VisualElement { pickingMode = PickingMode.Ignore };
                p.style.width = 22; p.style.height = 22; p.style.marginLeft = 3; p.style.marginRight = 3;
                // trying out your own pack: green once you've scored it
                bool done = test ? Builder.Course?.IsPack == true && i < Builder.Course.Shots.Count && Builder.Course.Shots[i].Done
                    : !s.Repeating && i < s.Results.Count;
                bool now = i == (pack ? s.PackShot : s.Results.Count) && s.State != RunState.Result;
                p.style.backgroundColor = done ? (test || s.Results[i] ? Good : Bad) : Bg;
                float bw = now ? 3 : 0;
                p.style.borderTopWidth = bw; p.style.borderBottomWidth = bw; p.style.borderLeftWidth = bw; p.style.borderRightWidth = bw;
                p.style.borderTopColor = Ink; p.style.borderBottomColor = Ink; p.style.borderLeftColor = Ink; p.style.borderRightColor = Ink;
                pips.Add(p);
            }
            chipsRow.Clear();

            bool steps = s.ExampleVisible && spot.Steps != null;
            Show(tipCard, waiting && !string.IsNullOrEmpty(spot.Tip));
            tipHead.text = steps ? "HOW TO" : "TIP";
            tipText.text = steps ? $"1. {spot.Steps[0]}\n2. {spot.Steps[1]}\nWatch the ghost, then shoot at the green part of the net." : spot.Tip;

            Show(prompts, waiting);
            if (waiting)
                SetPrompts($"s|{s.ExampleOn}|{s.Repeating}|{pack}|{test}|{c.HelpKey}|{c.RetryKey}|{c.NextKey}|{c.MenuKey}", () =>
                {
                    Prompt(ForwardCap(), "Skate to start");
                    if (!pack) Prompt(c.HelpKey, s.ExampleOn ? "Hide example" : "Show me how");
                    else if (!test) Prompt(c.HelpKey, s.Repeating ? "Start scored run" : "Repeat shot");
                    Prompt(c.RetryKey, test || s.Repeating ? "Retry" : "Restart");
                    Prompt(c.NextKey, pack ? "Next shot" : "Next spot");
                    Prompt(c.MenuKey, test ? "Back to builder" : "Menu");
                });
        }

        static void TickBanner()
        {
            if (banner == null) return;
            float left = bannerUntil - Time.unscaledTime;
            if (left <= 0f) { banner.style.display = DisplayStyle.None; return; }
            banner.style.display = DisplayStyle.Flex;
            banner.style.opacity = Mathf.Clamp01(left / Mathf.Min(0.4f, bannerLength));
        }

        public static void Destroy()
        {
            Menu.Destroy();
            host?.RemoveFromHierarchy();
            split = null;
            host = top = objectiveBox = targetRow = chipsRow = pips = tipCard = prompts = banner = lag = lagBars = null;
            lagText = null; lagShown = -1;
            promptKey = null;
        }
    }
}
