// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace PuckControl
{
    /// <summary>The course builder as one of the game's own UI views (mouse, held player and Esc work like its windows).</summary>
    internal sealed class BuilderView : UIView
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

        public override bool DimsScene => false;
        // Puck's chat and scoreboard shortcuts check this separately from mouse capture.
        public override bool BlocksGameInput => base.BlocksGameInput || Builder.FormOpen;
        protected override bool ShouldBeVisible => Builder.IsOpen;
        protected override UITransition ShowTransition => FadeTransition.Window;
        protected override VisualElement ResolveView(VisualElement root) => Builder.Build(root);

        protected override bool HandleCancel()
        {
            if (!Builder.IsOpen) return false;
            Builder.Cancel();
            return true;
        }
    }

    /// <summary>
    /// The builder draws a local copy of a course or one shot at a time with its own camera.
    /// Nothing reaches the server until you press Test.
    /// </summary>
    internal static partial class Builder
    {
        // Sizes in 1280 x 720 units, scaled to the game's 1920 x 1080 panel.
        const float K = 1.5f, CellW = 92f, CellH = 82f, ShelfGap = 4f, TabH = 32f;
        const float ShelfPad = 6f, ShelfH = TabH + ShelfGap + CellH + 2 * ShelfPad;
        static readonly Color Panel = Menu.Window, Cell = Menu.Row, Over = new Color(0.31f, 0.31f, 0.31f),
            Good = new Color(0.35f, 1f, 0.55f), Bad = Menu.Bad;

        public static bool IsOpen { get; private set; }
        static NumberControl quick;
        internal static bool FormOpen => parameters != null || Courses.Publishing || quick?.Editing == true;
        /// <summary>The course being built. It stays yours while you're out skating it.</summary>
        public static Course Course { get; private set; }
        /// <summary>You're on the ice trying it out; finishing brings you back here.</summary>
        public static bool Testing => !IsOpen && Course != null && View.Testing != null;

        // ---------- open / close ----------

        public static bool Open(Course c, string tab = null, string tool = null)
        {
            if (view == null || !Rink.Ensure() || CourseRules.MakeFrame() is not Frame f) { Menu.Status("Join Practice first.", bad: true); return false; }
            bool same = Course == c;
            if (!same)
            {
                Course = c; shot = 0;
                undo.Clear(); redo.Clear();
                Home();
            }
            Course.At(shot);
            if (!same && Course.IsDrill) FrameStage();
            frame = f;
            if (tab != null) shelf = tab;
            SetTool(tool);
            Pick(); message = null; reopenAt = 0f;
            Menu.Close();
            if (Modes.Active != null) Modes.Stop();
            View.Testing = null;
            IsOpen = true;
            Stage.Enter();
            if (!root) root = Pieces.Root("PC_Builder", frame);
            live = Child("live"); ghost = Child("ghost");
            dirty = true;
            Markers.ShowCourse(false);
            Hud.ClearBanner();
            HideGame(true);
            view.BringToFront();
            Render();
            return true;
        }

        /// <summary>Puts the arena back. The course stays in hand only if you're about to skate it.</summary>
        static void Leave(bool keep)
        {
            if (IsOpen)
            {
                IsOpen = false;
                if (quick?.Editing == true) quick.ResetDraft();
                quick = null;
                CloseParameters();
                Courses.ClosePublish();
                HideGame(false);
                Stage.Exit();
                Markers.ShowCourse(true);
                if (root) UnityEngine.Object.Destroy(root.gameObject);
                root = live = ghost = null; built.Clear(); routeObject = null;
                drag?.Put(Vector2.zero);   // never save an unfinished drag outside the boards
                doing = Doing.None; button = -1; drag = null; grab = null; hover = null;
                ShowBox(null); HideTip();
                Courses.Save();
            }
            if (!keep) { Course = null; reopenAt = 0f; View.Testing = null; }
        }

        public static void Close() => Leave(false);

        /// <summary>Back arrow: to the Courses tab.</summary>
        static void Back()
        {
            var c = Course;
            Leave(false);
            Courses.ShowMine(c);
            Menu.Tab = MenuTab.Courses;
            Menu.Open();
        }

        /// <summary>The mod is going away, or the game dropped its UI.</summary>
        public static void Destroy()
        {
            Close();
            view = null;
        }

        /// <summary>Esc: calls off what the mouse is doing, then puts the piece down, then lets go of the picked ones.</summary>
        public static void Cancel()
        {
            if (parameters != null) { CloseParameters(); return; }
            if (Courses.Publishing) { Courses.ClosePublish(); return; }
            if (quick?.Editing == true) { quick.ResetDraft(); view.Focus(); return; }
            if (doing != Doing.None) { if (drag != null) { drag.Put(Vector2.zero); drag = null; } Stop(); }
            else if (tool != null || mode != Doing.None) SetTool(null);
            else Pick();
            dirty = true;
            Render();
        }

        static string TestWhy => Course.IsPack ? Course.Shots[shot].Why : Course.Why;

        static bool stageOnly;
        static void TestStage()
        {
            var preview = Course.NewDrill(Course.Name);
            preview.Tip = Course.Tip;
            preview.Shots[0] = Course.Stage.Copy();
            preview.At(0);
            if (!View.StartCourse(preview, 0, out var why)) { Say(why); return; }
            stageOnly = true;
            Leave(true);
        }

        static void Test()
        {
            stageOnly = false;
            if (TestWhy != null) return;
            if (!View.StartCourse(Course.Copy(), shot, out var why)) { Say(why); return; }
            Leave(true);
        }

        /// <summary>"Finish it" in the menu: out on the ice at once, and into the builder after.</summary>
        public static void TestFromMenu(Course c)
        {
            stageOnly = false;
            int at = c.IsPack ? Mathf.Max(0, c.Shots.FindIndex(s => !s.Done)) : 0;
            if (!View.StartCourse(c.Copy(), at, out var why)) { Menu.Status(why, bad: true); return; }
            Course = c; shot = at;
            undo.Clear(); redo.Clear(); Home();
            Menu.Close();
        }

        /// <summary>You got round your own course.</summary>
        public static void Finished(float time)
        {
            if (Course == null) return;
            if (stageOnly)
            {
                Hud.ShowBanner($"Stage {shot + 1} clear", $"{time:0.0}s", 1.5f, Good);
                reopenAt = Time.unscaledTime + 1.4f;
                return;
            }
            Course.Finished(time);
            Courses.Save();
            Hud.ShowBanner("Finished", $"{Course.Time:0.0}s", 1.5f, Good);
            reopenAt = Time.unscaledTime + 1.4f;
        }

        /// <summary>You scored one of your own shots. All of them, and the pack can be shared.</summary>
        public static void Scored(int n)
        {
            if (Course?.IsPack != true || n < 0 || n >= Course.Shots.Count) return;
            Course.Shots[n].Done = true;
            Courses.Save();
            // the builder opens on the one you'd shoot next
            shot = Course.NextPlayable(n, unscored: true);
            if (shot != n) return;
            int draft = Course.Shots.FindIndex(s => s.Why != null);
            if (draft >= 0) shot = draft;
            Hud.ShowBanner(draft < 0 ? "Every shot scored" : $"Finish shot {draft + 1}", "", 1.5f, Good);
            reopenAt = Time.unscaledTime + 1.4f;
        }

        /// <summary>From the ice back to the builder (the menu key while testing, or after a finish).</summary>
        public static void Return() { if (Course != null) Open(Course); }

        static float reopenAt;

        // ---------- the course and what you're doing to it ----------

        static Frame frame;
        /// <summary>The shot of the pack you're working on.</summary>
        static int shot;
        static readonly List<(Course c, int shot)> undo = new List<(Course, int)>(), redo = new List<(Course, int)>();
        static string shelf = "route";
        static Kinds.Tab[] Shelves => Course.IsDrill ? Kinds.DrillTabs : Course.IsPack ? Kinds.ShotTabs : Kinds.Tabs;
        static Kind tool;
        static int? turn;
        /// <summary>What you've picked: click, Shift+click for one more, or drag a box.</summary>
        static readonly List<Item> sel = new List<Item>();
        static Item picked => sel.Count == 1 ? sel[0] : null;
        /// <summary>What the next defender you place does.</summary>
        static int mind;
        static string message; static float messageUntil;
        static bool dirty;

        static List<Item> Items => Course.Items;

        static void Pick(IEnumerable<Item> items = null)
        {
            var now = items?.ToList() ?? new List<Item>();
            sel.Clear(); sel.AddRange(now);
            pivot = null; dirty = true;
        }
        static void Pick(Item i) => Pick(new[] { i });

        static bool messageGood;

        internal static void Say(string s, bool good = false) { message = s; messageGood = good; messageUntil = Time.unscaledTime + (good ? 6f : 2.5f); Render(); }

        static void Snap() => Snap(Course.Copy());

        static void Snap(Course before, bool layoutChanged = true)
        {
            undo.Add((before, shot));
            if (undo.Count > 100) undo.RemoveAt(0);
            redo.Clear();
            if (layoutChanged) Edited();
        }

        static void Edited() { if (Course.IsPack) Course.Shots[shot].Done = false; else Course.Time = 0f; dirty = true; }

        static void Swap(List<(Course c, int shot)> from, List<(Course c, int shot)> to)
        {
            if (from.Count == 0) return;
            to.Add((Course.Copy(), shot));
            var (old, at) = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            // the copy is exactly how it was, so a shot you'd scored then still counts
            Course.Name = old.Name; Course.Tip = old.Tip; Course.Gold = old.Gold; Course.Silver = old.Silver;
            Course.Items = old.Items; Course.Shots = old.Shots; Course.Time = old.Time;
            GoTo(at, at != shot);
        }

        // ---------- a pack's shots ----------

        static void GoTo(int n, bool frameStage = true)
        {
            if (Course.Multi) { shot = Mathf.Clamp(n, 0, Course.Shots.Count - 1); Course.At(shot); }
            if (Course.IsDrill && frameStage) FrameStage();
            Pick(); message = null;
            Render();
        }

        static void AddShot(PackShot s, int at)
        {
            if (Course.Shots.Count >= Course.Capacity) { Say($"Limit reached ({Course.Capacity})"); return; }
            if (Course.Count + s.Items.Count > Course.MaxItems) { Say($"Limit of {Course.MaxItems} pieces"); return; }
            Snap(Course.Copy(), layoutChanged: Course.IsDrill);
            s.Done = false;
            Course.Shots.Insert(at, s);
            GoTo(at);
        }

        static void NewShot()
        {
            AddShot(Course.IsDrill ? PackShot.Stage() : new PackShot(), Course.Shots.Count);
            if (Items.Count == 0) { shelf = Shelves[0].Id; SetTool("start"); Render(); }
        }

        static void RemoveShot()
        {
            if (Course.Shots.Count < 2) return;
            Snap(Course.Copy(), layoutChanged: Course.IsDrill);
            Course.Shots.RemoveAt(shot);
            SetTool(null);
            GoTo(shot);
        }

        static void MoveShot(int by)
        {
            int at = shot + by;
            var shots = Course.Shots;
            if (at < 0 || at >= shots.Count) return;
            Snap(Course.Copy(), layoutChanged: Course.IsDrill);
            (shots[shot], shots[at]) = (shots[at], shots[shot]);
            GoTo(at);
        }

        static void UseSetup(PackShot setup)
        {
            if (Items.Count != 0) return;
            if (Course.Count + setup.Items.Count > Course.MaxItems) { Say($"Limit of {Course.MaxItems} pieces"); return; }
            Snap();
            Course.Shots[shot] = setup;
            SetTool(null);
            GoTo(shot);
            if (Course.IsDrill) return;
            // Frame the offensive zone with both pass origins above the shelf.
            Home();
            want.T = new Vector3(29f, 0f, 2f);
            want.D *= 0.76f;
            now = want.Copy();
        }

        static void AimPass()
        {
            var s = Course.Shots[shot];
            var p = s.Puck;
            if (Vector2.Distance(s.Blade, new Vector2(p.X, p.Z)) < 0.75f) { Say("Move the puck away from the blade first"); return; }
            var before = Course.Copy();
            var old = p.Copy();
            s.AimPass();
            if (!CourseRules.Fits(p)) { p.Set(old); Say("Move the puck away from the boards first"); return; }
            if (p.R != old.R || p.V != old.V) Snap(before);
            Render();
        }

        const float Kmh = 3.6f;
        static float Speed(Item puck) => Mathf.Round(puck.V * Kmh * 10f) / 10f;

        static void SetTool(string id) => Hold(id != null ? Kinds.Get(id) : null);

        static void Hold(Kind k)
        {
            mode = Doing.None;
            tool = k;
            template = k == null ? null : new Item(k.Id, 0, 0);
            turn = null;
            if (tool != null) Pick();
            dirty = true;
        }

        static float Round(float v, float g) => Mathf.Round(v / g) * g;

        /// <summary>Where a piece goes for a point you aim at: on the grid, or at the net.</summary>
        static Item Where(Kind k, Vector3 p, int r)
        {
            float g = k.Grid;
            var i = k.AtNet ? new Item(k.Id, p.x, p.z) : new Item(k.Id, Round(p.x, g), Round(p.z, g), r);
            if (k.AtNet) CourseRules.SnapToNet(i);
            if (k == tool) { i.Length = template.Length; i.V = template.V; i.Pace = template.Pace; i.Range = template.Range; }
            return i;
        }

        static int Norm(int r) => ((r % 360) + 360) % 360;

        static int Toward(Vector3 p, float x, float z, int step) => Norm(Mathf.RoundToInt(Mathf.Atan2(z - p.z, x - p.x) * Mathf.Rad2Deg / step) * step);

        /// <summary>Until you turn one yourself: gates face away from the step before them, a shot's start faces the net and
        /// its puck goes to whoever stands there.</summary>
        static int Facing(Kind k, Vector3 p)
        {
            if (Course.IsPack && k.Id == "start") return Toward(p, CourseRules.GoalX, 0f, k.Turn);
            if (k.Id == "passer" && Course.Start != null)
            {
                var origin = Where(k, p, 0);
                return Course.Shots[shot].PassAngle(origin);
            }
            if (k.Id is "puck" or "mate") return Course.Start is Item s ? Toward(p, s.X, s.Z, k.Turn) : 0;
            if (!k.Id.StartsWith("gate") && !k.Id.StartsWith("finish")) return k.Id == "start" && p.x > 0f ? 180 : 0;
            var l = CourseRules.Steps(Items).LastOrDefault() ?? Course.Start;
            if (l == null) return 0;
            float dx = p.x - l.X, dz = p.z - l.Z;
            if (dx * dx + dz * dz < 1f) return l.R;
            return Toward(new Vector3(l.X, 0f, l.Z), p.x, p.z, 15);
        }

        // ---------- walls that join up, and rows ----------

        static float Mm(float v) => Mathf.Round(v * 1000f) / 1000f + 0f;   // a code keeps 3 decimals (+ 0: no "-0")
        static Vector2 Flat(Vector3 p) => new Vector2(p.x, p.z);
        static float Angle(Vector2 v) => Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg;

        static IEnumerable<(Vector2 at, Vector2 way)> EndsOf(Item i) => i.Kind.Ends.Select(e =>
        {
            float z = e.at.y * i.Stretch;
            Vector2 a = CourseRules.ToWorld(i, e.at.x, z), b = CourseRules.ToWorld(i, e.at.x + e.way.x, z + e.way.y);
            return (a, b - a);
        });

        /// <summary>The wall ends around here that nothing is joined to yet.</summary>
        static List<(Vector2 at, Vector2 way)> Loose(Vector2 p, List<Item> except)
        {
            var near = Items.FindAll(i => i.Kind.Ends != null && except?.Contains(i) != true && (new Vector2(i.X, i.Z) - p).sqrMagnitude < 225f).SelectMany(EndsOf).ToList();
            return near.FindAll(a => near.Count(b => (a.at - b.at).sqrMagnitude < 0.01f) == 1);
        }

        /// <summary>Puts a wall you aim at `p` end to end with one that's close. Turns: it carries on the way the other one
        /// points. Otherwise it stays turned like it is.</summary>
        static bool Join(Item i, Vector2 p, bool turns, out Vector2 joint, List<Item> except = null)
        {
            joint = default;
            if (i.Kind.Ends == null) return false;
            float best = turns ? i.Width / 2f + 0.4f : 0.9f;
            Item to = null;
            foreach (var (q, way) in Loose(p, except))
                foreach (var e in i.Kind.Ends)
                {
                    var t = new Item(i.K, 0f, 0f, turns ? Norm(Mathf.RoundToInt(Angle(-way) - Angle(e.way))) : i.R) { Length = i.Length };
                    Vector2 c = q - CourseRules.ToWorld(t, e.at.x, e.at.y * t.Stretch);
                    float d = (c - p).magnitude;
                    if (d >= best) continue;
                    best = d; to = t; t.X = Mm(c.x); t.Z = Mm(c.y); joint = q;
                }
            if (to == null) return false;
            i.Set(to);
            return true;
        }

        /// <summary>The same piece is already right there.</summary>
        static bool Taken(Item i)
        {
            int same = i.K is "cone" or "tire" ? 1 : i.Kind.Gear || i.Kind.Straight ? 180 : 360;
            return i.Kind.One == null && Items.Any(o => o.K == i.K && Mathf.Abs(o.X - i.X) < 0.05f && Mathf.Abs(o.Z - i.Z) < 0.05f && (o.R - i.R) % same == 0);
        }

        /// <summary>Where the row you're dragging starts.</summary>
        static Vector2 rowFrom;
        static bool InRow => doing == Doing.Place && moved && tool?.Row > 0f;

        static Vector2 RowStart(Vector3 p)
        {
            var at = Flat(p);
            if (tool.Ends == null) return new Vector2(Round(p.x, tool.Grid), Round(p.z, tool.Grid));
            var near = Loose(at, null).OrderBy(e => (e.at - at).sqrMagnitude).FirstOrDefault();
            if (near.way != default && (near.at - at).magnitude < 1f) return near.at;
            // the wall in your hand already sits against one
            return turn == null && Join(template.Copy(), at, true, out var joint) ? joint : new Vector2(Round(p.x, tool.Grid), Round(p.z, tool.Grid));
        }

        /// <summary>Walls end to end, or cones and tires evenly spaced, from where you pressed to where you are. It stops at the boards.</summary>
        static List<Item> Row(Vector3 p)
        {
            Vector2 d = Flat(p) - rowFrom;
            int a = Mathf.RoundToInt(Angle(d) / 15f) * 15;
            Vector2 dir = new Vector2(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad));
            bool wall = tool.Ends != null;
            float spacing = wall ? template.Width : tool.Id == "cone" ? coneSpacing : tool.Row;
            int n = Mathf.RoundToInt(Vector2.Dot(d, dir) / spacing);
            n = wall ? Mathf.Max(1, n) : n + 1;
            var row = new List<Item>();
            for (int i = 0; i < n; i++)
            {
                var c = rowFrom + dir * spacing * (wall ? i + 0.5f : i);
                var it = new Item(tool.Id, Mm(c.x), Mm(c.y), wall ? Norm(a - 90) % 180 : turn ?? 0) { Length = template.Length };
                if (i > 0 && (!CourseRules.Fits(it) || Course.Count + row.Count >= Course.MaxItems)) break;
                if (!Taken(it)) row.Add(it);
            }
            return row;
        }

        /// <summary>What a click here would place.</summary>
        static List<Item> Plan(Vector3 p)
        {
            if (InRow) return Row(p);
            int r = turn ?? Facing(tool, p);
            var o = Where(tool, p, r);
            if (tool.Ends != null) Join(o, Flat(p), turn == null, out _);
            if (o.K == "man") o.Ai = mind;
            var plan = tool.Parts == null ? new List<Item> { o } : tool.Parts.Select(q =>
            {
                var w = CourseRules.ToWorld(o, tool.Id == "cones" ? q.X * coneSpacing / 3f : q.X, q.Z);
                var i = q.Copy();
                i.X = Mm(w.x); i.Z = Mm(w.y); i.R = Norm(q.R + r);
                return i;
            }).ToList();
            if (tool.Id == "passer" && Items.Find(i => i.K == "puck") is Item old && old.V > 0f)
                plan[0].V = old.V;
            plan.RemoveAll(Taken);
            return plan;
        }

        static void Place(Vector3 p)
        {
            var plan = Plan(p);
            if (plan.Count == 0) return;   // it's all there already
            if (plan.Any(i => !CourseRules.Fits(i))) { Say("That doesn't fit inside the boards"); return; }
            int replaced = plan.Count(i => i.Kind.One != null && Items.Any(o => o.Kind.One == i.Kind.One));
            if (Course.Count + plan.Count - replaced > Course.MaxItems) { Say($"A {(Course.IsPack ? "pack" : "course")} holds {Course.MaxItems} pieces"); return; }
            Snap();
            foreach (var i in plan)
            {
                if (i.Kind.One != null)
                    Items.RemoveAll(o => o.Kind.One == i.Kind.One);
                Items.Add(i);
            }
            message = null;
            // a shot needs both: the puck comes right after the start, then how hard it's passed
            if (Course.IsPack && tool.Id == "start" && !Items.Any(i => i.K == "puck")) SetTool("puck");
            else if (tool.Id is "puck" or "passer") { SetTool(null); Pick(plan[0]); }
            else if (tool.One != null) SetTool(null);
            Click(); Render();
        }

        /// <summary>What the picked pieces turn round. It stays put while you keep turning them.</summary>
        static Vector2? pivot;

        static void Rotate(int d)
        {
            if (tool != null)
            {
                int now = turn ?? (aim is Vector3 p ? Facing(tool, p) : 0);
                if (tool.Ends != null && turn == null && aim is Vector3 q) { var o = Where(tool, q, now); Join(o, Flat(q), true, out _); now = o.R; }
                turn = Norm(now + tool.Turn * d);
                dirty = true; Render();
                return;
            }
            var turning = sel.FindAll(i => !i.Kind.AtNet);
            if (turning.Count == 0 || drag != null) return;
            int by = turning.Count == 1 ? turning[0].Kind.Turn : 45;
            var was = turning.Select(i => i.Copy()).ToList();
            var mid = pivot ?? (turning.Count == 1 ? new Vector2(was[0].X, was[0].Z)
                : new Vector2(Round((was.Min(i => i.X) + was.Max(i => i.X)) / 2f, 0.75f), Round((was.Min(i => i.Z) + was.Max(i => i.Z)) / 2f, 0.75f)));
            var before = Course.Copy();
            // against the boards not every turn fits: on to the next one that does
            for (int a = by; a < 360; a += by)
            {
                var hub = new Item("cone", mid.x, mid.y, Norm(a * d));
                for (int n = 0; n < was.Count; n++)
                {
                    var w = CourseRules.ToWorld(hub, was[n].X - mid.x, was[n].Z - mid.y);
                    if (was.Count > 1) { turning[n].X = Mm(w.x); turning[n].Z = Mm(w.y); }
                    turning[n].R = Norm(was[n].R + a * d);
                }
                if (!turning.TrueForAll(CourseRules.Fits)) continue;
                pivot = mid;
                Snap(before);
                Render();
                return;
            }
            for (int n = 0; n < was.Count; n++) turning[n].Set(was[n]);
            Say("It doesn't fit any other way round");
        }

        static void Delete()
        {
            if (sel.Count == 0 || drag != null) return;
            Snap();
            Items.RemoveAll(sel.Contains);
            Pick();
            Render();
        }

        // ---------- copies ----------

        /// <summary>What Ctrl+C took. You can place it in another shot or course too.</summary>
        static List<Item> clip = new List<Item>();

        /// <summary>The start, the finish and the puck are one of a kind.</summary>
        static bool Copies(Item i) => i.Kind.One == null;

        static void Copy() { if (sel.Any(Copies)) { clip = Course.CopyItems(sel.FindAll(Copies)); Say(clip.Count == 1 ? "Copied" : $"Copied {clip.Count} pieces", true); } }
        static void Paste() => HoldCopy(clip);

        static void Duplicate() => HoldCopy(sel.FindAll(Copies));

        static void HoldCopy(List<Item> items)
        {
            items = items.FindAll(i => Course.IsDrill || (Course.IsPack ? !i.Kind.Step : i.K is not ("puck" or "mate")));   // a pack has no gates
            if (items.Count == 0) return;
            if (items.Count == 1)
            {
                int r = items[0].R; mind = items[0].K == "man" ? items[0].Ai : mind;
                SetTool(items[0].K);
                template = items[0].Copy();
                turn = r;
            }
            else
            {
                // held by the piece nearest the middle, so they all land on the grid they were on
                float x = (items.Min(i => i.X) + items.Max(i => i.X)) / 2f, z = (items.Min(i => i.Z) + items.Max(i => i.Z)) / 2f;
                var by = items.OrderBy(i => (new Vector2(i.X, i.Z) - new Vector2(x, z)).sqrMagnitude).First();
                Hold(new Kind
                {
                    Id = "copies", Name = $"{items.Count} pieces", Grid = by.Kind.Grid, Turn = 45,
                    Parts = items.Select(i => { var c = i.Copy(); c.X -= by.X; c.Z -= by.Z; return c; }).ToArray()
                });
            }
            message = null;
            Render();
        }

        static List<Item> Men => sel.FindAll(i => i.K == "man");

        /// <summary>What the picked defenders do, or the ones you're about to place.</summary>
        static void Mind(int m)
        {
            if (tool != null)
            {
                if (m == Minds.Stand) template.Pace = template.Range = 0f;
                mind = m;
            }
            else if (Men.Any(i => i.Ai != m))
            {
                Snap();
                foreach (var i in Men) { i.Ai = m; if (m == Minds.Stand) i.Pace = i.Range = 0f; }
            }
            dirty = true; Render();
        }

        /// <summary>Moves the picked step one earlier or later in the order you skate them.</summary>
        static void Order(int d)
        {
            var steps = CourseRules.Steps(Items);
            int n = steps.IndexOf(picked), m = n + d;
            if (n < 0 || m < 0 || m >= steps.Count) return;
            Snap();
            int a = Items.IndexOf(steps[n]), b = Items.IndexOf(steps[m]);
            (Items[a], Items[b]) = (Items[b], Items[a]);
            Render();
        }

        // ---------- the view over the rink ----------

        const float Fov = 26f;
        sealed class Look { public float Az, El, D; public Vector3 T; public Look Copy() => (Look)MemberwiseClone(); }
        static Look want = new Look(), now = new Look();
        static float viewW = 1920f, viewH = 1080f;

        static void Home()
        {
            want = new Look { Az = -2f, El = 0.74f, D = 122f / Mathf.Min(1f, viewW / viewH / 1.6f), T = new Vector3(-2f, 0f, 2f) };
            if (Course != null && Course.IsPack) { want.T.x = 18f; want.D *= 0.62f; }   // shots are taken at this end
            now = want.Copy();
        }

        /// <summary>Drags the rink by this many pixels: the view goes the other way.</summary>
        static void Pan(float dx, float dy)
        {
            float s = want.D * 2f * Mathf.Tan(Fov / 2f * Mathf.Deg2Rad) / viewH, sa = Mathf.Sin(want.Az), ca = Mathf.Cos(want.Az), se = Mathf.Max(0.4f, Mathf.Sin(want.El));
            MoveTo(want.T + s * new Vector3(dx * sa - dy * ca / se, 0f, dx * ca + dy * sa / se));
        }

        static void MoveTo(Vector3 t) =>
            want.T = new Vector3(Mathf.Clamp(t.x, -CourseRules.HalfX, CourseRules.HalfX), 0f, Mathf.Clamp(t.z, -CourseRules.HalfZ, CourseRules.HalfZ));

        /// <summary>Camera on a course point, from a direction. The picture sits a little high, clear of the shelf.</summary>
        internal static void Aim(Camera cam, Transform under, Vector3 at, float az, float el, float d, float fov, float aspect, float up)
        {
            float c = Mathf.Cos(el);
            Vector3 from = at + d * new Vector3(c * Mathf.Cos(az), Mathf.Sin(el), -c * Mathf.Sin(az));
            cam.transform.position = under.TransformPoint(Pieces.Local(from.x, from.y, from.z));
            cam.transform.rotation = Quaternion.LookRotation(under.TransformPoint(Pieces.Local(at.x, at.y, at.z)) - cam.transform.position, Vector3.up);
            var m = Matrix4x4.Perspective(fov, aspect, 1f, 600f);
            m.m12 -= up * 2f;
            cam.fieldOfView = fov;
            cam.projectionMatrix = m;
        }

        static void AimCamera() =>
            Aim(Stage.Cam, root, now.T, now.Az, now.El, now.D, Fov, Mathf.Max(0.1f, viewW / viewH), ShelfH * K * 0.42f / viewH);

        /// <summary>A pointer position (panel pixels from the top left) as a ray in the course root's space.</summary>
        static Ray RayAt(Vector2 p)
        {
            var m = (Stage.Cam.projectionMatrix * Stage.Cam.worldToCameraMatrix).inverse;
            float x = p.x / viewW * 2f - 1f, y = 1f - p.y / viewH * 2f;
            Vector3 a = m.MultiplyPoint(new Vector3(x, y, -1f)), b = m.MultiplyPoint(new Vector3(x, y, 1f));
            return new Ray(root.InverseTransformPoint(a), root.InverseTransformDirection(b - a).normalized);
        }

        /// <summary>The spot on the ice you aim at, in course coordinates.</summary>
        static Vector3? Hit(Vector2 at)
        {
            var ray = RayAt(at);
            if (ray.direction.y > -0.001f) return null;
            var p = ray.origin - ray.direction * (ray.origin.y / ray.direction.y);
            return new Vector3(p.z, 0f, p.x);
        }

        static Item Under(Vector2 at) => Pieces.Hit(RayAt(at), Items, _ => true);

        // ---------- mouse ----------

        /// <summary>What the held button is doing. Left: places the piece in your hand, moves pieces or picks them with a box.
        /// Right moves the view, middle turns it.</summary>
        enum Doing { None, Place, Move, Box, Pan, Turn }
        static Doing doing, mode;  // optional persistent left-drag camera tool

        static void SetMode(Doing next)
        {
            SetTool(null);
            mode = next;
            message = null;
            Render();
        }

        static void Choose(Kind k)
        {
            SetTool(tool == k ? null : k.Id);
            message = null;
            Render();
        }

        // A new stage can be at the other end of the rink. Keep its pass origin and
        // finish in view, allowing for the toolbar and the foreshortening of the ice.
        static void FrameStage()
        {
            Home();
            if (Items.Count > 0)
            {
                float x0 = Items.Min(i => i.X), x1 = Items.Max(i => i.X);
                float z0 = Items.Min(i => i.Z), z1 = Items.Max(i => i.Z);
                float aspect = Mathf.Max(1, viewW / viewH);
                float along = (x1 - x0 + 9) * 2.8f / aspect;
                float across = (z1 - z0 + 8) * 3.6f;
                float distance = Mathf.Max(36, Mathf.Max(along, across) + (x1 - x0) * 0.35f);
                if (distance < want.D)
                {
                    want.D = distance;
                    MoveTo(new Vector3((x0 + x1) / 2, 0, (z0 + z1) / 2));
                }
            }
            now = want.Copy();
        }

        static void FrameSelection()
        {
            if (sel.Count == 0) return;
            float x0 = sel.Min(i => i.X), x1 = sel.Max(i => i.X), z0 = sel.Min(i => i.Z), z1 = sel.Max(i => i.Z);
            MoveTo(new Vector3((x0 + x1) / 2, 0, (z0 + z1) / 2));
            want.D = Mathf.Clamp((new Vector2(x1 - x0, z1 - z0).magnitude + 9f) * 3.2f, 28f, 170f);
        }

        static Vector2 last, down;
        static int button = -1;
        static bool moved;
        static Vector2? hover;
        static Vector3? aim, grabbed;
        static Item grab;

        /// <summary>The pieces you're dragging by one of them: where they were, and how far the last place they fitted is.</summary>
        sealed class Drag
        {
            public Item Lead;
            public List<Item> Moving, From;
            public Course Before;
            public Vector2 Fitted;
            public bool Ok = true;
            public void Put(Vector2 by)
            {
                for (int n = 0; n < Moving.Count; n++) { Moving[n].X = Mm(From[n].X + by.x); Moving[n].Z = Mm(From[n].Z + by.y); }
            }
        }
        static Drag drag;

        static void OnDown(PointerDownEvent e)
        {
            if (button >= 0) return;
            view.Focus();
            catcher.CapturePointer(e.pointerId);
            button = e.button;
            hover = last = down = e.localPosition;
            moved = false;
            grabbed = Hit(down);
            var left = Keyboard.current?.spaceKey.isPressed == true ? Doing.Pan : mode;
            grab = button == 0 && left == Doing.None && tool == null ? Under(down) : null;
            doing = button == 1 ? Doing.Pan : button == 2 ? Doing.Turn : button != 0 ? Doing.None
                : left != Doing.None ? left : tool != null ? Doing.Place : grab != null && !e.shiftKey ? Doing.Move : Doing.Box;
            if (doing == Doing.Place && tool.Row > 0f && grabbed is Vector3 p) rowFrom = RowStart(p);
        }

        static void OnMove(PointerMoveEvent e)
        {
            Vector2 p = e.localPosition, d = p - last;
            hover = p;
            if (button < 0) return;
            last = p;
            if (!moved && (p - down).magnitude < 5f * K) { last = down; return; }
            moved = true;
            switch (doing)
            {
                case Doing.Move:
                    if (drag == null) StartDrag();
                    MoveDrag(p);
                    break;
                case Doing.Box: ShowBox(Between(down, p)); break;
                case Doing.Pan:
                    // the spot you took hold of stays under the cursor
                    want.T = now.T;
                    if (grabbed is Vector3 from && Hit(p) is Vector3 to && (to - now.T).magnitude < 150f) MoveTo(now.T + from - to);
                    else Pan(d.x, d.y);
                    now.T = want.T;
                    AimCamera();
                    break;
                case Doing.Turn:
                    want.Az -= d.x / K * 0.006f;
                    want.El = Mathf.Clamp(want.El + d.y / K * 0.005f, 0.16f, 1.5f);
                    break;
            }
        }

        static void OnUp(PointerUpEvent e)
        {
            if (e.button != button) return;
            var was = doing;
            button = -1;
            catcher.ReleasePointer(e.pointerId);
            if (e.button == 1 && !moved) { doing = Doing.None; Cancel(); return; }
            if (was == Doing.Place && Hit(e.localPosition) is Vector3 p) Place(p);
            else if (drag != null) EndDrag();
            else if (was == Doing.Box && moved)
            {
                var box = Between(down, e.localPosition);
                var inside = Items.FindAll(i => InBox(i, box));
                Pick(e.shiftKey ? sel.Union(inside) : inside);
                message = null;
            }
            else if ((was == Doing.Box || was == Doing.Move) && !moved)
            {
                if (!e.shiftKey) Pick(grab != null ? new[] { grab } : null);
                else if (grab != null) Pick(sel.Contains(grab) ? sel.Where(i => i != grab) : sel.Append(grab));
                message = null;
                if (grab != null) Click();
            }
            Stop();
            dirty = true; Render();
        }

        /// <summary>The mouse is done with whatever it was doing.</summary>
        static void Stop()
        {
            doing = Doing.None; grab = null;
            ShowBox(null);
        }

        static Rect Between(Vector2 a, Vector2 b) => Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

        static bool InBox(Item i, Rect box)
        {
            var at = new List<Vector2> { new Vector2(i.X, i.Z) };
            if (i.Kind.Ends != null) at.AddRange(EndsOf(i).Select(e => e.at));
            return at.Any(p => box.Contains(ScreenOf(p.x, 0f, p.y))) || box.Contains(ScreenOf(i.X, 1f, i.Z));
        }

        static void ShowBox(Rect? r)
        {
            if (box == null) return;
            box.style.display = r != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (!(r is Rect b)) return;
            box.style.left = b.x; box.style.top = b.y; box.style.width = b.width; box.style.height = b.height;
        }

        static void OnWheel(WheelEvent e)
        {
            e.StopPropagation();
            // a notch is 3 in Unity's UI and 100 in a browser, which is what the prototype was tuned on
            float delta = Mathf.Clamp(e.delta.y * 100f / 3f, -120f, 120f), d = Mathf.Clamp(want.D * Mathf.Exp(delta * 0.0016f), 14f, 170f);
            if (d < want.D && Hit(e.localMousePosition) is Vector3 p) want.T = Vector3.Lerp(want.T, p, 1f - d / want.D);
            want.D = d;
        }

        static void StartDrag()
        {
            if (!sel.Contains(grab)) Pick(grab);
            var moving = sel.FindAll(i => !i.Kind.AtNet);
            drag = new Drag { Before = Course.Copy(), Lead = grab.Copy(), Moving = moving, From = Course.CopyItems(moving) };
        }

        static void MoveDrag(Vector2 at)
        {
            if (grab.Kind.AtNet || !(Hit(at) is Vector3 p) || !(grabbed is Vector3 from)) return;
            p += new Vector3(drag.Lead.X, 0f, drag.Lead.Z) - from;
            var w = Where(grab.Kind, p, grab.R);
            w.Length = grab.Length;
            Join(w, Flat(p), false, out _, drag.Moving);
            var by = new Vector2(w.X - drag.Lead.X, w.Z - drag.Lead.Z);
            drag.Put(by);
            drag.Ok = drag.Moving.TrueForAll(CourseRules.Fits);
            if (drag.Ok) drag.Fitted = by;
            dirty = true;
        }

        static void EndDrag()
        {
            var d = drag;
            drag = null;
            d.Put(d.Fitted);
            if (d.Fitted != Vector2.zero) { pivot = null; Snap(d.Before); }
            if (!d.Ok) Say("That doesn't fit inside the boards");
        }

        // ---------- every frame ----------

        public static void Tick()
        {
            if (Course != null && !IsOpen)
            {
                if (reopenAt > 0f && Time.unscaledTime >= reopenAt) { reopenAt = 0f; Return(); }
                return;
            }
            if (!IsOpen) return;
            if (!View.Available || !root || !Rink.Ensure()) { Close(); return; }
            if (view.resolvedStyle.width > 1f && (viewW != view.resolvedStyle.width || viewH != view.resolvedStyle.height))
            {
                viewW = view.resolvedStyle.width; viewH = view.resolvedStyle.height;
                SizeTitle();
            }
            Stage.Keep();
            if (!FormOpen && button < 0) Keys();
            if (tipOwner != null) PositionTip();
            if (message != null && Time.unscaledTime > messageUntil) { message = null; Render(); }

            float k = 1f - Mathf.Pow(1f - 0.22f, Time.unscaledDeltaTime * 60f);
            now.Az = Mathf.Lerp(now.Az, want.Az, k); now.El = Mathf.Lerp(now.El, want.El, k); now.D = Mathf.Lerp(now.D, want.D, k);
            now.T = Vector3.Lerp(now.T, want.T, k);
            AimCamera();
            if (dirty) Draw();
            if (tool != null && parameters == null) Hover();
        }

        static void Keys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            bool shift = kb.shiftKey.isPressed, ctrl = kb.ctrlKey.isPressed || kb.leftCommandKey.isPressed;
            // letters follow the keyboard layout, like the mod's other keys
            bool Hit(string key) => kb.FindKeyOnCurrentKeyboardLayout(key)?.wasPressedThisFrame == true;
            if (ctrl)
            {
                if (Hit("z")) { if (shift) Swap(redo, undo); else Swap(undo, redo); }
                else if (Hit("y")) Swap(redo, undo);
                else if (Hit("d")) Duplicate();
                else if (Hit("c")) Copy();
                else if (Hit("v")) Paste();
                else if (Hit("a")) { SetTool(null); Pick(Items); Render(); }
                return;
            }
            if (Hit("p")) { OpenParameters(!CanTune); return; }
            if (kb.homeKey.wasPressedThisFrame) Home();
            if (Hit("f")) FrameSelection();
            if (Hit("v")) SetMode(Doing.None);
            if (Course.Multi)
            {
                int by = (kb.pageDownKey.wasPressedThisFrame ? 1 : 0) - (kb.pageUpKey.wasPressedThisFrame ? 1 : 0);
                if (by != 0 && shot + by >= 0 && shot + by < Course.Shots.Count) { SetTool(null); GoTo(shot + by); }
            }
            for (int i = 0; i < shelfKinds.Length; i++)
                if (kb[Key.Digit1 + i].wasPressedThisFrame) Choose(shelfKinds[i]);
            if (Hit("r")) Rotate(shift ? -1 : 1);
            if (kb.deleteKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) Delete();
            // W A S D by place on the keyboard, like skating
            float x = (kb.aKey.isPressed ? 1 : 0) - (kb.dKey.isPressed ? 1 : 0), y = (kb.wKey.isPressed ? 1 : 0) - (kb.sKey.isPressed ? 1 : 0);
            if (x != 0f || y != 0f) Pan(x * 1700f * Time.unscaledDeltaTime, y * 1700f * Time.unscaledDeltaTime);
            want.Az += ((kb.qKey.isPressed ? 1 : 0) - (kb.eKey.isPressed ? 1 : 0)) * 1.6f * Time.unscaledDeltaTime;
        }

        // ---------- drawing the course ----------

        static Transform root, live, ghost;
        internal static GameObject Scene => root ? root.gameObject : null;
        static GameObject routeObject;
        sealed class Shown { public GameObject Go, Ring; public string Look; public bool Ok; }
        static readonly Dictionary<Item, Shown> built = new Dictionary<Item, Shown>();
        static string ghostLook;

        static Transform Child(string name)
        {
            var old = root.Find(name);
            if (old) return old;
            var t = new GameObject(name).transform;
            t.SetParent(root, false);
            return t;
        }

        static void Draw()
        {
            dirty = false;
            foreach (var gone in built.Keys.Where(i => !Items.Contains(i)).ToList()) { UnityEngine.Object.Destroy(built[gone].Go); built.Remove(gone); }
            foreach (var i in Items)
            {
                bool ok = drag == null || drag.Ok || !drag.Moving.Contains(i), on = sel.Contains(i);
                string look = $"{i.K} {i.V} {i.Ai} {i.Length} {i.Range} {ok}";
                if (!built.TryGetValue(i, out var b) || b.Look != look)
                {
                    if (b != null) UnityEngine.Object.Destroy(b.Go);
                    built[i] = b = new Shown { Go = Pieces.Build(i, live, ok), Look = look };
                }
                Pieces.Put(b.Go.transform, i);
                if (b.Ring && (!on || b.Ok != ok)) { UnityEngine.Object.Destroy(b.Ring); b.Ring = null; }
                if (on && !b.Ring) { b.Ring = Pieces.Outline(new Item(i.K, 0f, 0f), b.Go.transform, ok); b.Ok = ok; }
            }
            if (routeObject) UnityEngine.Object.Destroy(routeObject);
            routeObject = new GameObject("line");
            routeObject.transform.SetParent(root, false);
            if (Course.IsPack)
            {
                Pieces.Build(Target, routeObject.transform);
                Pieces.PassLine(Course.Shots[shot], routeObject.transform);
            }
            else if (Course.Start != null)
            {
                Pieces.Dashes(CourseRules.Route(Items), routeObject.transform);
                if (Course.IsDrill) Pieces.PassLine(Course.Stage, routeObject.transform);
            }
            if (tool == null) ClearGhost();
            Render();
        }

        /// <summary>Marks the net every shot of a pack goes at.</summary>
        internal static readonly Item Target = new Item("goal", CourseRules.GoalX, 0f);

        static void ClearGhost()
        {
            ghostLook = null; aim = null;
            if (ghost) foreach (Transform t in ghost) UnityEngine.Object.Destroy(t.gameObject);
        }

        /// <summary>The piece in your hand, standing where a click would put it. Red: it won't fit there.</summary>
        static void Hover()
        {
            aim = hover != null && (doing == Doing.None || doing == Doing.Place) ? Hit(hover.Value) : aim;
            if (hover == null || !(aim is Vector3 p)) { ClearGhost(); return; }
            var plan = Plan(p);
            bool ok = plan.TrueForAll(CourseRules.Fits);
            string look = string.Join("|", plan.Select(i => $"{i.K} {i.X} {i.Z} {i.R} {i.Ai} {i.Length} {i.Range} {ok}"));
            if (look == ghostLook) return;
            ClearGhost();
            ghostLook = look; aim = p;
            if (tool.Row > 0f) Render();   // how many are in the row
            foreach (var i in plan)
            {
                Pieces.Build(i, ghost, ok);
                if (plan.Count < 3) Pieces.Outline(i, ghost, ok);
            }
        }

        // ---------- the screen ----------

        static VisualElement view, catcher, pieces, tabs, hint, strip, box;
        static Label tip, testLabel;
        static Button tipOwner;
        static Label title;
        static readonly Dictionary<string, Button> tools = new Dictionary<string, Button>();
        static Button test, publish;

        /// <summary>For the headless checks.</summary>
        internal static VisualElement Root => view;
        internal static VisualElement Catcher => catcher;
        internal static void TestLook(float az, float el, float d, Vector3 t) { want = new Look { Az = az, El = el, D = d, T = t }; now = want.Copy(); if (root) AimCamera(); }
        internal static void TestHover(Vector2? p) => hover = p;
        internal static void TestPick(params Item[] i) => Pick(i);
        /// <summary>Where a course point is on the screen, in panel pixels.</summary>
        internal static Vector2 ScreenOf(float x, float y, float z)
        {
            var p = (Stage.Cam.projectionMatrix * Stage.Cam.worldToCameraMatrix).MultiplyPoint(root.TransformPoint(Pieces.Local(x, y, z)));
            return new Vector2((p.x + 1f) / 2f * viewW, (1f - p.y) / 2f * viewH);
        }

        internal static VisualElement Build(VisualElement uiRoot)
        {
            Close();
            paints.Clear(); tools.Clear(); cells.Clear(); tipOwner = null;
            view = new VisualElement { name = "PuckControlBuilder", pickingMode = PickingMode.Ignore, focusable = true };
            view.AddToClassList("view");
            Fill(view);
            catcher = new VisualElement { name = "Rink", pickingMode = PickingMode.Position };
            Fill(catcher);
            catcher.RegisterCallback<PointerDownEvent>(OnDown);
            catcher.RegisterCallback<PointerMoveEvent>(OnMove);
            catcher.RegisterCallback<PointerUpEvent>(OnUp);
            catcher.RegisterCallback<PointerCaptureOutEvent>(_ => { if (button >= 0) { button = -1; if (drag != null) EndDrag(); Stop(); dirty = true; } });
            catcher.RegisterCallback<PointerLeaveEvent>(_ => { if (button < 0) { hover = null; } });
            catcher.RegisterCallback<WheelEvent>(OnWheel);
            view.Add(catcher);
            box = new VisualElement { name = "Box", pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.backgroundColor = new Color(1f, 1f, 1f, 0.14f);
            box.style.borderLeftWidth = box.style.borderRightWidth = box.style.borderTopWidth = box.style.borderBottomWidth = 2f;
            box.style.borderLeftColor = box.style.borderRightColor = box.style.borderTopColor = box.style.borderBottomColor = Color.white;
            view.Add(box);
            ShowBox(null);

            var left = Bar(view, 46);
            left.style.left = left.style.top = 12 * K;
            left.Add(IconButton("back", "back", 38, Back, "Back to courses"));
            title = Menu.Text(left, Px(19), Color.white, true);
            title.style.marginLeft = 4 * K; title.style.marginRight = 12 * K; title.style.marginBottom = 0;
            left.style.minHeight = 46 * K; left.style.height = StyleKeyword.Auto;
            title.style.whiteSpace = WhiteSpace.Normal;
            left.Add(IconButton("details", "edit", 38, () => OpenParameters(true), "Edit name, tip and targets"));

            var middle = new VisualElement { pickingMode = PickingMode.Ignore };
            middle.style.position = Position.Absolute; middle.style.left = 0; middle.style.right = 0; middle.style.top = 12 * K;
            middle.style.alignItems = Align.Center;
            view.Add(middle);
            var bar = Bar(middle, 46);
            bar.style.position = Position.Relative;
            void Tool(VisualElement row, string id, string icon, string description, Action act)
            {
                var b = IconButton(id, icon, 38, act, description);
                tools[id] = b;
                row.Add(b);
            }
            Tool(bar, "undo", "undo", "Undo   Ctrl+Z", () => Swap(undo, redo));
            Tool(bar, "redo", "redo", "Redo   Ctrl+Y", () => Swap(redo, undo));
            Divider(bar);
            Tool(bar, "backturn", "backturn", "Rotate left   Shift+R", () => Rotate(-1));
            Tool(bar, "turn", "turn", "Rotate right   R", () => Rotate(1));
            Tool(bar, "copy", "copy", "Duplicate pieces   Ctrl+D", Duplicate);
            Tool(bar, "del", "del", "Delete pieces   Del", Delete);

            strip = Bar(middle, 40);
            strip.style.position = Position.Relative; strip.style.marginTop = 8 * K;
            var right = Menu.Row0();
            right.style.position = Position.Absolute; right.style.right = right.style.top = 12 * K;
            publish = WideButton("publish", "upload", "Publish", () => Courses.OpenPublish(view, Course));
            test = WideButton("test", "play", "Test", Test);
            testLabel = test.Q<Label>();
            right.Add(publish); right.Add(test);
            view.Add(right);

            const int railHeight = 212;
            var rail = Bar(view, railHeight);
            rail.style.left = 12 * K; rail.style.top = Length.Percent(46); rail.style.marginTop = -railHeight * K / 2;
            rail.style.flexDirection = FlexDirection.Column;
            rail.style.justifyContent = Justify.SpaceAround;
            Tool(rail, "select", "select", "Select and move   V", () => SetMode(Doing.None));
            Tool(rail, "pan", "pan", "Pan   Right-drag or Space+drag", () => SetMode(Doing.Pan));
            Tool(rail, "orbit", "orbit", "Orbit   Middle-drag", () => SetMode(Doing.Turn));
            Tool(rail, "focus", "focus", "Frame selection   F", FrameSelection);
            Tool(rail, "home", "home", "Reset view   Home", Home);

            var bottom = new VisualElement { pickingMode = PickingMode.Ignore };
            bottom.style.position = Position.Absolute; bottom.style.left = 0; bottom.style.right = 0; bottom.style.bottom = 12 * K;
            bottom.style.alignItems = Align.Center;
            view.Add(bottom);
            hint = Bar(bottom, 46);
            hint.style.position = Position.Relative;
            hint.style.marginBottom = 8 * K;
            var dock = Bar(bottom, ShelfH);
            dock.style.position = Position.Relative;
            dock.style.flexDirection = FlexDirection.Column;
            dock.style.paddingTop = dock.style.paddingBottom = ShelfPad * K;
            tabs = Menu.Row0();
            tabs.name = "ShelfTabs";
            tabs.style.marginBottom = ShelfGap * K;
            dock.Add(tabs);
            pieces = Menu.Row0();
            pieces.name = "ShelfPieces";
            dock.Add(pieces);
            tip = Menu.Text(view, Px(15), Color.white, true);
            tip.name = "ToolTip";
            tip.style.position = Position.Absolute;
            tip.style.backgroundColor = Panel;
            tip.style.paddingLeft = tip.style.paddingRight = 10 * K;
            tip.style.paddingTop = tip.style.paddingBottom = 5 * K;
            HideTip();
            uiRoot.Add(view);
            return view;
        }

        static void Divider(VisualElement parent, int height = 22)
        {
            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.width = 1 * K; line.style.height = height * K; line.style.backgroundColor = Over;
            line.style.marginLeft = line.style.marginRight = 6 * K;
            parent.Add(line);
        }

        static int Px(float v) => Mathf.RoundToInt(v * K);

        static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0; e.style.right = 0; e.style.top = 0; e.style.bottom = 0;
        }

        static VisualElement Bar(VisualElement parent, float h)
        {
            var b = new VisualElement { pickingMode = PickingMode.Position };
            b.style.position = Position.Absolute;
            b.style.flexDirection = FlexDirection.Row; b.style.alignItems = Align.Center;
            b.style.height = h * K;
            b.style.backgroundColor = Panel;
            b.style.paddingLeft = b.style.paddingRight = 4 * K;
            parent.Add(b);
            return b;
        }

        /// <summary>A button without the game's fixed size and hover colours: ours change with what's going on.</summary>
        static Button Plain(Action act)
        {
            var b = new Button { text = "" };
            b.clicked += () => { if (parameters == null) { HideTip(); Click(); act(); } };
            Menu.NoBorder(b);
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.paddingLeft = b.style.paddingRight = b.style.paddingTop = b.style.paddingBottom = 0;
            b.style.borderTopLeftRadius = b.style.borderTopRightRadius = b.style.borderBottomLeftRadius = b.style.borderBottomRightRadius = 0;
            b.style.flexShrink = 0;
            b.style.alignItems = Align.Center; b.style.justifyContent = Justify.Center;
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.RegisterCallback<PointerEnterEvent>(_ => { b.userData = true; Paint(b); ShowTip(b); });
            b.RegisterCallback<PointerLeaveEvent>(_ => { b.userData = false; Paint(b); if (tipOwner == b) HideTip(); });
            b.RegisterCallback<FocusEvent>(_ => { Paint(b); ShowTip(b); });
            b.RegisterCallback<BlurEvent>(_ => { Paint(b); if (tipOwner == b) HideTip(); });
            return b;
        }

        // The player's runtime panel has no native editor tooltips. Keep hints out of hit testing.
        static void ShowTip(Button b)
        {
            if (string.IsNullOrEmpty(b.tooltip) || b.panel == null) return;
            tipOwner = b;
            tip.text = b.tooltip;
            tip.style.display = DisplayStyle.Flex;
            PositionTip();
        }

        static void HideTip()
        {
            tipOwner = null;
            tip.style.display = DisplayStyle.None;
        }

        static void PositionTip()
        {
            if (!IsOpen || tipOwner.panel == null || Courses.Publishing || !tipOwner.visible || tipOwner.worldBound.width == 0) { HideTip(); return; }
            var bounds = tipOwner.worldBound;
            float w = tip.layout.width, h = tip.layout.height;
            if (float.IsNaN(w) || float.IsNaN(h)) return;
            bool side = bounds.xMin < 20 * K && bounds.y > 70 * K;
            float x = side ? bounds.xMax + 12 * K : bounds.center.x - w / 2;
            float y = side ? bounds.center.y - h / 2 : bounds.y < viewH / 2 ? bounds.yMax + 8 * K : bounds.yMin - h - 8 * K;
            // Leave the shot strip and the piece controls clickable and visible.
            if (tipOwner.parent == strip || (Course.Multi && tools.ContainsValue(tipOwner) && !side))
                y = strip.worldBound.yMax + 6 * K;
            tip.style.left = Mathf.Clamp(x, 4, viewW - w - 4);
            tip.style.top = Mathf.Clamp(y, 4, viewH - h - 4);
        }

        static readonly Dictionary<Button, (Color back, bool on)> paints = new Dictionary<Button, (Color, bool)>();

        static void Look2(Button b, Color back, bool on = false) { paints[b] = (back, on); Paint(b); }

        static void Paint(Button b)
        {
            if (!paints.TryGetValue(b, out var p)) return;
            bool over = b.enabledSelf && (b.userData is true || b.panel?.focusController.focusedElement == b);
            bool remove = b.name == "Builder-del" || b.name == "Hint-remove";
            b.style.backgroundColor = p.on ? Menu.Ink : over ? (remove ? Menu.Danger : Over) : p.back;
            var ink = p.on ? Panel : Menu.Ink;
            if (!b.enabledSelf) ink.a = 0.4f;
            b.style.color = ink;
            b.style.opacity = 1f;   // the rink never shines through a button
            foreach (var l in b.Query<Label>().ToList()) l.style.color = ink;
            if (b.Q("icon") is VisualElement i) i.style.unityBackgroundImageTintColor = ink;
        }

        static VisualElement Picture(string path, float w, float h)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.width = w * K; e.style.height = h * K; e.style.flexShrink = 0;
            if (Hud.Embedded(path) is Texture2D t && t) e.style.backgroundImage = new StyleBackground(t);
            return e;
        }

        static Button IconButton(string name, string icon, int size, Action act, string description)
        {
            var b = Plain(act);
            b.name = "Builder-" + name;
            b.tooltip = description;
            b.style.width = b.style.height = size * K;
            var i = Picture("icons/b_" + icon + ".png", 21, 21);
            i.name = "icon";
            b.Add(i);
            Look2(b, Panel);
            return b;
        }

        static void Caption(Button b, string text, int size)
        {
            b.style.flexDirection = FlexDirection.Row;
            b.style.width = StyleKeyword.Auto;
            b.style.paddingLeft = b.style.paddingRight = 12 * K;
            var label = Menu.Text(b, Px(size), Color.white, true);
            label.text = text; label.style.marginLeft = 6 * K; label.style.marginBottom = 0;
        }

        static Button WideButton(string id, string icon, string text, Action act)
        {
            var b = IconButton(id, icon, 46, act, null);
            Caption(b, text.ToUpperInvariant(), 18);
            b.style.marginLeft = 7 * K;
            return b;
        }

        static void Click() => Menu.Click();

        static void SizeTitle()
        {
            title.style.maxWidth = Mathf.Max(120 * K, viewW / 2 - 255 * K);
            title.style.fontSize = Px(Course.Name.Length > 21 ? 15 : 19);
        }

        /// <summary>Everything on the screen that follows from the state. Cheap enough to redo on each change.</summary>
        static void Render()
        {
            if (view == null || Course == null) return;
            title.text = Course.Name.ToUpperInvariant();
            SizeTitle();
            Look2(tools["select"], Panel, mode == Doing.None && tool == null);
            Look2(tools["pan"], Panel, mode == Doing.Pan);
            Look2(tools["orbit"], Panel, mode == Doing.Turn);
            void On(string id, bool on) { tools[id].SetEnabled(on); Paint(tools[id]); }
            On("undo", undo.Count > 0); On("redo", redo.Count > 0);
            On("focus", sel.Count > 0);
            bool rotate = tool != null ? !tool.AtNet : sel.Any(i => !i.Kind.AtNet);
            On("turn", rotate); On("backturn", rotate);
            On("copy", sel.Any(Copies)); On("del", sel.Count > 0);
            string why = TestWhy; bool cleared = Course.Proven;
            string label = Course.IsDrill ? "Test all" : Course.IsPack ? "Test shot" : "Test";
            testLabel.text = (Course.Count == 0 ? label : why ?? label).ToUpperInvariant();
            test.SetEnabled(why == null);
            Look2(test, Cell, why == null && !cleared);
            publish.style.display = cleared ? DisplayStyle.Flex : DisplayStyle.None;
            Look2(publish, Cell, true);
            RenderShots();
            RenderShelf();
            RenderHint(cleared);
        }

        /// <summary>One square per shot, green once you've scored it, and one more to add another.</summary>
        static void RenderShots()
        {
            foreach (var b in paints.Keys.Where(b => b.name.StartsWith("Shot-")).ToList()) paints.Remove(b);
            strip.Clear();
            strip.style.display = Course.Multi ? DisplayStyle.Flex : DisplayStyle.None;
            if (!Course.Multi) return;
            void Square(string id, string text, bool on, bool done, Action act)
            {
                var b = Plain(act);
                b.name = "Shot-" + id;
                b.text = text;
                b.tooltip = Course.IsDrill ? (id == "add" ? "Add stage" : $"Stage {id}") : id == "add" ? "Add shot" : $"Shot {id}" + (done ? "   Scored" : "");
                b.style.width = b.style.height = 32 * K; b.style.marginLeft = b.style.marginRight = 1 * K;
                b.style.fontSize = Px(16); b.style.unityFontStyleAndWeight = FontStyle.Bold;
                if (done) { b.style.borderBottomWidth = 3 * K; b.style.borderBottomColor = Pieces.Green; }
                Look2(b, Panel, on);
                strip.Add(b);
            }
            for (int i = 0; i < Course.Shots.Count; i++) { int n = i; Square((n + 1).ToString(), (n + 1).ToString(), n == shot, Course.Shots[n].Done, () => { SetTool(null); GoTo(n); }); }
            if (Course.Shots.Count < Course.Capacity) Square("add", "+", false, false, NewShot);
        }

        static string shelfShown;
        static Kind[] shelfKinds;
        static readonly Dictionary<string, Button> cells = new Dictionary<string, Button>();

        static Button ShelfButton(string id, float width, float height, Action act)
        {
            var b = Plain(act);
            b.name = "Shelf-" + id;
            b.style.width = width * K;
            b.style.height = height * K;
            b.style.marginLeft = b.style.marginRight = ShelfGap * K / 2;
            return b;
        }

        static void RenderShelf()
        {
            if (!Shelves.Any(t => t.Id == shelf)) shelf = Shelves[0].Id;
            string shown = (Course.IsDrill ? "drill " : Course.IsPack ? "pack " : "course ") + shelf;
            if (shelfShown != shown || pieces.childCount == 0)
            {
                shelfShown = shown;
                pieces.Clear(); cells.Clear(); tabs.Clear();
                foreach (var b in paints.Keys.Where(b => b.name.StartsWith("Shelf-")).ToList()) paints.Remove(b);
                // Both rows fill the same dock. Switching categories only changes the piece widths.
                float rowWidth = Shelves.Max(t => t.Kinds.Length) * (CellW + ShelfGap);
                float tabWidth = rowWidth / Shelves.Length - ShelfGap;
                foreach (var t in Shelves)
                {
                    var b = ShelfButton("tab-" + t.Id, tabWidth, TabH, () => { shelf = t.Id; SetTool(null); Render(); });
                    b.style.flexDirection = FlexDirection.Row;
                    var i = Picture("icons/b_" + t.Id + ".png", 18, 18);
                    i.style.marginRight = 5 * K;
                    i.name = "icon";
                    b.Add(i);
                    Menu.Text(b, Px(15), Color.white, true).text = t.Name.ToUpperInvariant();
                    Look2(b, Cell, t.Id == shelf);
                    tabs.Add(b);
                }
                shelfKinds = Shelves.First(t => t.Id == shelf).Kinds;
                float pieceWidth = rowWidth / shelfKinds.Length - ShelfGap;
                foreach (var k in shelfKinds)
                {
                    var b = ShelfButton(k.Id, pieceWidth, CellH, () => Choose(k));
                    b.Add(Picture("pieces/" + k.Id + ".png", 87, 60));
                    Menu.Text(b, Px(15), Color.white, true).text = k.Name;
                    var key = Menu.Text(b, Px(12), Color.white, true);
                    key.style.position = Position.Absolute; key.style.left = 6 * K; key.style.top = 3 * K;
                    key.text = (cells.Count + 1).ToString(); key.style.opacity = 0.8f;
                    pieces.Add(b);
                    cells[k.Id] = b;
                }
            }
            foreach (var c in cells) Look2(c.Value, Cell, tool != null && c.Key == tool.Id);
        }

        static void RenderHint(bool cleared)
        {
            quick = null;
            hint.Clear();
            foreach (var old in paints.Keys.Where(x => x.name.StartsWith("Hint-")).ToList()) paints.Remove(old);
            void Act(string id, string text, bool on, Action act, bool apart = false, bool chosen = false)
            {
                string icon = id switch
                {
                    "earlier" => "left", "later" => "right", "remove" => "del",
                    "mind0" => "stand", "mind1" => "slide", "mind2" => "guard", "mind3" => "chase",
                    "give" => "aim", "hands" => "cones", "mine" => "copy", "slot" => "aim", "cross" => "shot", "pressure" => "chase", _ => id
                };
                if (apart) Divider(hint);
                var b = IconButton(id, icon, 36, act, text);
                b.name = "Hint-" + id;
                if (id is "play" or "give" or "hands" or "mine" or "slot" or "cross" or "pressure" or "aim") { Caption(b, text, 16); b.tooltip = null; }
                b.style.marginLeft = b.style.marginRight = 1 * K;
                b.SetEnabled(on);
                Look2(b, Cell, chosen);
                hint.Add(b);
            }
            void Number(string id, string unit, float value, float min, float max, int decimals, Action<float> set)
            {
                quick = new NumberControl("Hint-" + id, unit, value, min, max, decimals, v => { Snap(); set(v); });
                quick.style.flexBasis = 258 * K;
                quick.style.marginLeft = quick.style.marginRight = 6 * K;
                hint.Add(quick);
            }
            // what defenders do: the one they all do now is lit
            void Minded(List<int> now)
            {
                for (int m = 0; m < Minds.Names.Length; m++) { int n = m; Act("mind" + m, Minds.Names[m], true, () => Mind(n), m == 0, now.TrueForAll(o => o == n)); }
            }
            void Line(string s, Color c)
            {
                var l = Menu.Text(hint, Px(16), c, true);
                l.style.marginLeft = l.style.marginRight = 8 * K; l.style.marginBottom = 0; l.text = s;
            }
            var steps = CourseRules.Steps(Items);
            if (message != null) Line(message, messageGood ? Good : Bad);
            else if (mode != Doing.None) Line(mode == Doing.Pan ? "Drag to pan   ·   V to select" : "Drag to orbit   ·   V to select", Menu.Ink);
            else if (InRow && aim is Vector3 to) Line($"{tool.Name}   {Row(to).Count}", Color.white);
            else if (Course.IsDrill && Items.Count == 0 && (tool?.Id == "start" || tool == null))
            {
                Line($"Stage {shot + 1}", Color.white);
                Act("hands", "Stickhandling", true, () => UseSetup(Samples.Hands()), true);
                Act("cross", "Receive & shoot", true, () => UseSetup(Samples.Receive(false)));
                Act("give", "Give & go", true, () => UseSetup(Samples.GiveAndGo()));
                Act("pressure", "Back pressure", true, () => UseSetup(Samples.Receive(true)));
                Act("mine", "From mine", true, ImportStage, true);
                if (Course.Shots.Count > 1) Act("remove", "Remove empty stage", true, RemoveShot);
            }
            else if (Course.IsPack && Items.Count == 0 && (tool?.Id == "start" || tool == null && Course.Shots.Count == 1))
            {
                Line("Start with", Color.white);
                Act("slot", "Slot shot", true, () => UseSetup(Samples.Slot(false)), true);
                Act("cross", "Cross-slot pass", true, () => UseSetup(Samples.Slot(true)));
                Act("pressure", "Back pressure", true, () => UseSetup(Samples.Slot(true, true)));
            }
            else if (tool?.Id == "man") { Line(tool.Name, Color.white); Minded(new List<int> { mind }); }
            else if (tool?.Id == "mate") Line("Give & go   ·   Pass to the circle and receive the return", Color.white);
            else if (tool?.Id == "passer") Line("Passer   ·   Place the feed, then adjust its speed", Color.white);
            else if (tool?.Id == "rebound") Line("Rebounder   ·   Bank a pass off either yellow side", Color.white);
            else if (tool?.Id is "deke" or "bars" or "triangle") Line(tool.Name + "   ·   Slide the puck under the bar", Color.white);
            else if (tool != null)
                Line(tool.Name + (tool.AtNet ? "   ·   Place at either net" : tool.Row > 0f ? "   ·   Drag for a row" : "   ·   Click to place") + "   ·   Esc to stop", Color.white);
            else if (picked?.K == "puck")
            {
                var puck = picked;
                Line("Pass speed", Color.white);
                Number("speed", "km/h", Speed(puck), 0, CourseRules.MaxSpeed * Kmh, 1, v => puck.V = Mm(v / Kmh));
                Act("aim", "Pass to blade", Course.Start != null, AimPass, true);
            }
            else if (picked != null)
            {
                int n = steps.IndexOf(picked);
                if (n >= 0 && steps.Count > 1)
                {
                    Line($"{picked.Kind.Name}   {n + 1} of {steps.Count}", Color.white);
                    Act("earlier", "Earlier", n > 0, () => Order(-1), true);
                    Act("later", "Later", n + 1 < steps.Count, () => Order(1));
                }
                else Line(picked.Kind.Name, Color.white);
                if (picked.K == "man") Minded(new List<int> { picked.Ai });
            }
            else if (sel.Count > 1)
            {
                Line($"{sel.Count} pieces", Color.white);
                if (Men.Count > 0) Minded(Men.ConvertAll(i => i.Ai));
            }
            else if (Course.Multi)
            {
                var s = Course.Shots[shot];
                string unit = Course.IsDrill ? "stage" : "shot";
                Line(Course.IsDrill ? $"Stage {shot + 1}   ·   {s.Reps}×" : $"Shot {shot + 1}", s.Done ? Good : Color.white);
                if (Course.IsDrill) Act("play", "Test stage", s.StageWhy == null, TestStage);
                hint.Add(Picture("icons/timer.png", 18, 18));
                Number("time", "s", s.Time, PackShot.MinTime, Course.IsDrill ? PackShot.MaxStageTime : PackShot.MaxTime, 0, v => s.Time = (int)v);
                bool room = Course.Shots.Count < Course.Capacity && Course.Count + Items.Count <= Course.MaxItems;
                if (Course.Shots.Count > 1)
                {
                    Act("earlier", $"Move {unit} earlier", shot > 0, () => MoveShot(-1), true);
                    Act("later", $"Move {unit} later", shot + 1 < Course.Shots.Count, () => MoveShot(1));
                }
                Act("copy", $"Duplicate {unit}", room, () => AddShot(s.Copy(), shot + 1), true);
                Act("mirror", "Mirror copy", room && Items.Count > 0, () => AddShot(s.Mirrored(), shot + 1));
                Act("remove", $"Remove {unit}", Course.Shots.Count > 1, RemoveShot);
            }
            else if (cleared) Line($"Finished in {Course.Time:0.0}s", Good);
            if (CanTune && !InRow && mode == Doing.None && message == null && !(Course.IsDrill && Items.Count == 0 && Course.Shots.Count > 1))
                Act("tune", Course.IsDrill && sel.Count == 0 && !TuneTool ? "Stage settings   P" : "Edit parameters   P", true, () => OpenParameters(false), true);
            hint.style.display = hint.childCount > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // ---------- the rest of the game's screen ----------

        static readonly Dictionary<VisualElement, StyleEnum<Visibility>> hiddenViews = new Dictionary<VisualElement, StyleEnum<Visibility>>();

        /// <summary>The game's own HUD (chat, minimap, names, score) would sit on top of the rink you're building on.</summary>
        static void HideGame(bool hide)
        {
            if (!hide)
            {
                foreach (var pair in hiddenViews) pair.Key.style.visibility = pair.Value;
                hiddenViews.Clear();
                return;
            }
            void Hide(VisualElement e)
            {
                if (e == null || hiddenViews.ContainsKey(e)) return;
                hiddenViews.Add(e, e.style.visibility);
                e.style.visibility = Visibility.Hidden;
            }
            // MinimapView lives inside an unnamed template, outside the direct children below.
            Hide(Game.The<UIMinimap>()?.View);
            var keep = new[] { "ToastsView", "PopupsView", "OverlaysView", "PointerView", "SceneDim" };
            foreach (var layer in new[] { view.parent, Hud.Host()?.parent }.Where(l => l != null).Distinct())
                foreach (var e in layer.Children())
                {
                    if (e == view || e.Contains(view) || e.name == "PuckControlMenu" || keep.Contains(e.name) || e == Hud.Host()?.parent) continue;
                    if (!e.name.EndsWith("View") && !e.name.StartsWith("PuckControl")) continue;
                    Hide(e);
                }
        }
    }

    /// <summary>The rink on its own, for the builder and for course pictures: our camera, and without the hall, the stands
    /// and the people, who would stand between you and the ice.</summary>
    internal static class Stage
    {
        static readonly List<Renderer> hidden = new List<Renderer>();
        static readonly List<(Camera cam, int mask)> blind = new List<(Camera, int)>();
        static readonly Color Sky = new Color32(0x7f, 0x9a, 0xb3, 255);

        public static Camera Cam { get; private set; }

        static bool InTheWay(Renderer r)
        {
            for (var t = r.transform; t; t = t.parent)
            {
                if (t.name == "Hangar" || t.name.StartsWith("Spectator")) return true;
                if (t.name.StartsWith("PC_") || t.name.StartsWith("PuckControl")) return false;
                if (t.GetComponent<PlayerBody>() || t.GetComponent<Stick>() || t.GetComponent<Puck>() || t.GetComponent<Player>()) return true;
            }
            return r.bounds.max.y > Rink.IceY + 3.5f && r.bounds.size.x < 10f;   // banners and the clock, left hanging without the hall (the glass is one wide piece)
        }

        static void HideArena()
        {
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (!r.forceRenderingOff && InTheWay(r)) { r.forceRenderingOff = true; hidden.Add(r); }
        }

        static void ShowArena()
        {
            foreach (var r in hidden) if (r) r.forceRenderingOff = false;
            hidden.Clear();
        }

        static Camera NewCamera(string name)
        {
            var c = new GameObject(name).AddComponent<Camera>();
            c.clearFlags = CameraClearFlags.SolidColor;
            c.backgroundColor = Sky;
            c.nearClipPlane = 1f; c.farClipPlane = 600f;
            return c;
        }

        static float nextSweep;

        public static void Enter()
        {
            if (Cam) return;
            Cam = NewCamera("PC_BuilderCam");
            Cam.depth = 50f;
            Keep();
        }

        /// <summary>Each frame: the game may have switched cameras or put someone new on the ice.</summary>
        public static void Keep()
        {
            var b = CameraManager.GetActiveCamera();
            var main = b ? b.UnityCamera : null;
            if (main && main.cullingMask != 0) { blind.Add((main, main.cullingMask)); main.cullingMask = 0; }
            if (Time.unscaledTime < nextSweep) return;
            nextSweep = Time.unscaledTime + 1f;
            HideArena();
        }

        public static void Exit()
        {
            ShowArena();
            nextSweep = 0f;
            foreach (var (cam, mask) in blind) if (cam) cam.cullingMask = mask;
            blind.Clear();
            if (Cam) UnityEngine.Object.Destroy(Cam.gameObject);
            Cam = null;
        }

        /// <summary>A picture of a whole course on the rink, for the list and for the Workshop.</summary>
        public static Texture2D Shoot(Course c, int w, int h)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null || !Rink.Ensure() || !(CourseRules.MakeFrame() is Frame f)) return null;
            bool open = Cam;
            var editor = Builder.Scene;
            bool hideEditor = editor && editor.activeSelf;
            var root = Pieces.Root("PC_Picture", f);
            var cam = NewCamera("PC_PictureCam");
            RenderTexture rt = null;
            Texture2D shot = null;
            try
            {
                if (hideEditor) editor.SetActive(false);   // don't photograph the current stage over the preview
                if (c.IsDrill) c = c.Copy();   // preview the opening stage, regardless of the last edit
                // a pack: all its starts and pucks at once, with what stands in the way of the first shot
                foreach (var i in c.IsPack ? c.Shots.SelectMany((s, n) => n == 0 ? s.Items : s.Items.FindAll(i => i.Kind.One != null)) : c.Items) Pieces.Build(i, root);
                if (c.IsPack) Pieces.Build(Builder.Target, root);
                else if (c.Start != null) Pieces.Dashes(CourseRules.Route(c.Items), root);
                // the closest the camera can be with the rink still in the picture
                float az = -2f, el = 0.68f, fov = 22f, lo = 20f, hi = 500f, aspect = (float)w / h;
                for (int n = 0; n < 16; n++)
                {
                    float d = (lo + hi) / 2f;
                    Builder.Aim(cam, root, Vector3.zero, az, el, d, fov, aspect, 0f);
                    var m = cam.projectionMatrix * cam.worldToCameraMatrix;
                    bool fits = true;
                    foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) foreach (float y in new[] { 0f, 2f })
                    {
                        var p = m.MultiplyPoint(root.TransformPoint(Pieces.Local(sx * CourseRules.HalfX, y, sz * CourseRules.HalfZ)));
                        if (Mathf.Abs(p.x) > 1.12f || Mathf.Abs(p.y) > 1.12f) fits = false;
                    }
                    if (fits) hi = d; else lo = d;
                }
                Builder.Aim(cam, root, Vector3.zero, az, el, hi, fov, aspect, 0f);
                HideArena();
                Markers.ShowCourse(false);
                rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
                cam.targetTexture = rt;
                shot = new Texture2D(w, h, TextureFormat.RGB24, false) { name = "pc_course" };
                // Twice: a mesh made just now can be half there the first time it's drawn: stray or missing
                // pieces in the picture. Reading the first one back waits until the graphics card has it all.
                for (int n = 0; n < 2; n++)
                {
                    cam.Render();
                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    shot.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    RenderTexture.active = prev;
                }
                shot.Apply();
            }
            catch (Exception e) { Debug.LogWarning("[PuckControl] course picture: " + e.Message); }
            finally
            {
                cam.targetTexture = null;
                if (rt) RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(cam.gameObject);
                UnityEngine.Object.DestroyImmediate(root.gameObject);
                if (hideEditor && editor) editor.SetActive(true);
                if (!open) { ShowArena(); Markers.ShowCourse(true); }
            }
            return shot;
        }
    }
}
