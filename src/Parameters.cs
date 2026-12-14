// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckControl
{
    internal static partial class Builder
    {
        static VisualElement parameters;
        static Item template;
        static float coneSpacing = 3f;

        static bool TuneTool => tool?.Straight == true || tool?.Id is "cone" or "cones" || tool?.Id == "man" && mind != Minds.Stand;
        static bool CanTune => Course.Multi || sel.Any(i => !i.Kind.AtNet) || TuneTool;

        static void CloseParameters()
        {
            if (parameters == null) return;
            parameters.RemoveFromHierarchy();
            parameters = null;
            if (IsOpen) view.Focus();
        }

        // A flat form beside the rink. Values stay in the form until every field and footprint is valid.
        sealed class Form
        {
            readonly VisualElement panel = new VisualElement();
            readonly List<Func<string>> checks = new List<Func<string>>();
            TextField first;

            public Form(string heading)
            {
                parameters = new VisualElement { name = "Parameters" };
                Fill(parameters);
                parameters.style.backgroundColor = new Color(0, 0, 0, 0.22f);
                parameters.style.justifyContent = Justify.Center;
                parameters.style.alignItems = Align.FlexEnd;
                panel.style.width = 414 * K;
                panel.style.marginRight = 12 * K;
                panel.style.backgroundColor = Panel;
                panel.style.paddingLeft = panel.style.paddingRight = panel.style.paddingTop = panel.style.paddingBottom = 12 * K;
                parameters.Add(panel);
                var title = Menu.Text(panel, Px(19), Menu.Ink, true);
                title.text = heading.ToUpperInvariant();
                title.style.marginBottom = 8 * K;
            }

            public void Note(string text)
            {
                var label = Menu.Text(panel, Px(14), Menu.Dim);
                label.style.whiteSpace = WhiteSpace.Normal;
                label.style.marginBottom = 6 * K;
                label.text = text;
            }

            VisualElement Row(string label, int width)
            {
                var row = Menu.Row0();
                panel.Add(row);
                row.style.marginBottom = 5 * K;
                var l = Menu.Text(row, Px(15), Menu.Ink, true);
                l.text = label;
                l.style.width = width * K;
                l.style.marginBottom = 0;
                return row;
            }

            public TextField Field(string id, string label, string value, int max)
            {
                var row = Row(label, 54);
                var field = new TextField { name = "Param-" + id, value = value, maxLength = max };
                first ??= field;
                field.style.height = 33 * K;
                field.style.marginTop = field.style.marginBottom = field.style.marginLeft = field.style.marginRight = 0;
                field.style.flexGrow = 1; field.style.flexBasis = 0; field.style.minWidth = 0;
                row.Add(field);
                if (field.Q("unity-text-input") is VisualElement box)
                {
                    box.style.backgroundColor = Menu.Input; box.style.color = Menu.Ink;
                    box.style.fontSize = Px(16); box.style.unityTextAlign = TextAnchor.MiddleLeft;
                    box.style.paddingLeft = box.style.paddingRight = 8 * K;
                    box.style.overflow = Overflow.Hidden;
                    Menu.NoBorder(box);
                    box.style.borderBottomWidth = 2;
                    box.style.borderBottomColor = Cell;
                    field.RegisterCallback<FocusInEvent>(_ => box.style.borderBottomColor = Menu.Ink);
                    field.RegisterCallback<FocusOutEvent>(_ => box.style.borderBottomColor = Cell);
                }
                return field;
            }

            public void Number(string id, string label, string unit, float value, float min, float max, Action<float> set, bool whole = false, int decimals = 3)
            {
                var input = new NumberControl("Param-" + id, unit, value, min, max, whole ? 0 : decimals);
                Row(label, 120).Add(input);
                first ??= input.Field;
                checks.Add(() =>
                {
                    if (!input.TryValue(out float v))
                    {
                        string range = $"{min} to {max}" + (unit == "" ? "" : " " + unit);
                        string precision = whole ? "Whole numbers only." : decimals == 1 ? "Use up to one decimal place." : "Use up to three decimal places.";
                        return $"{label} must be from {range}. {precision}";
                    }
                    set(v);
                    return null;
                });
            }

            public void Show(Func<string> save)
            {
                var error = Menu.Text(panel, Px(14), Bad, true);
                error.style.whiteSpace = WhiteSpace.Normal;
                error.style.display = DisplayStyle.None;
                error.name = "Param-error";
                foreach (var field in panel.Query<TextField>().ToList())
                    field.RegisterValueChangedCallback(_ => error.style.display = DisplayStyle.None);
                void Apply()
                {
                    foreach (var check in checks)
                        if (check() is string issue) { Error(issue); return; }
                    if (save() is string why) { Error(why); return; }
                    CloseParameters();
                    message = null;
                    Render();
                }
                void Error(string issue)
                {
                    error.text = issue;
                    error.style.display = DisplayStyle.Flex;
                }
                var buttons = Menu.Row0();
                buttons.style.marginTop = 6 * K;
                panel.Add(buttons);
                foreach (var id in new[] { "Cancel", "Apply" })
                {
                    var b = Menu.SmallButton(id.ToUpperInvariant(), () => { Click(); if (id == "Apply") Apply(); else CloseParameters(); });
                    b.name = "Param-" + id;
                    b.style.flexGrow = 1; b.style.flexBasis = 0;
                    b.style.marginBottom = 0;
                    b.style.unityTextAlign = TextAnchor.MiddleCenter;
                    if (id == "Apply") { b.style.backgroundColor = Menu.Ink; b.style.color = Panel; b.style.marginRight = 0; }
                    buttons.Add(b);
                }
                parameters.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                    if (e.target is Button) return;
                    e.StopImmediatePropagation();
                    Apply();
                }, TrickleDown.TrickleDown);
                view.Add(parameters);
                first?.Focus();
            }
        }

        static void OpenParameters(bool details)
        {
            if (parameters != null || button >= 0 || Courses.Publishing) return;
            HideTip();
            ClearGhost();
            hover = null;
            if (details) { Details(); return; }

            var shotData = Course.IsPack ? Course.Shots[shot] : null;
            int seconds = shotData?.Time ?? 0;
            bool placing = TuneTool;
            var targets = sel.FindAll(i => !i.Kind.AtNet);
            if (Course.IsDrill && !placing && targets.Count == 0) { StageSettings(); return; }
            var source = placing ? template : targets.Count == 1 ? targets[0] : null;
            var edit = source?.Copy();
            if (placing && edit.K == "man") edit.Ai = mind;
            string name = source?.Kind.Name ?? (targets.Count > 1 ? $"{targets.Count} pieces" : $"Shot {shot + 1}");
            var form = new Form(name);
            float dx = 0, dz = 0, gap = coneSpacing;
            if (source != null && !placing)
            {
                form.Number("x", "Position X", "m", edit.X, -CourseRules.HalfX, CourseRules.HalfX, v => edit.X = v);
                form.Number("z", "Position Z", "m", edit.Z, -CourseRules.HalfZ, CourseRules.HalfZ, v => edit.Z = v);
                if (edit.K != "cone" && edit.Kind.Loop == 0)
                    form.Number("angle", "Rotation", "deg", edit.R, -360, 360, v => edit.R = Norm((int)v), true);
            }
            if (targets.Count > 1)
            {
                form.Number("x", "Move by X", "m", 0, -92, 92, v => dx = v);
                form.Number("z", "Move by Z", "m", 0, -45, 45, v => dz = v);
            }
            if (edit?.Kind.Straight == true)
                form.Number("length", "Wall length", "m", edit.Width, CourseRules.MinWall, CourseRules.MaxWall,
                    v => edit.Length = v == edit.Kind.W ? 0f : v);
            if (edit?.K == "puck")
            {
                float speed = Speed(edit);
                form.Number("speed", "Pass speed", "km/h", speed, 0, CourseRules.MaxSpeed * Kmh,
                    v => edit.V = v == speed ? source.V : Mm(v / Kmh), decimals: 1);
            }
            if (edit?.K == "mate")
            {
                float speed = Mathf.Round(edit.ReturnSpeed * Kmh * 10f) / 10f;
                form.Number("speed", "Return pass", "km/h", speed, 2 * Kmh, CourseRules.MaxSpeed * Kmh,
                    v => edit.V = v == speed ? source.V : Mm(v / Kmh), decimals: 1);
            }
            if (edit?.K == "man" && edit.Ai == Minds.Stand)
                form.Note("Choose a moving defender to set speed and range.");
            if (edit?.K == "man" && edit.Ai != Minds.Stand)
            {
                form.Note(Minds.Names[edit.Ai]);
                form.Number("pace", "Skating speed", "m/s", edit.Speed, Minds.MinSpeed, Minds.MaxSpeed, v => edit.Pace = v);
                form.Number("range", edit.Ai == Minds.Patrol ? "Each side" : "Roam radius", "m",
                    edit.Reach, Minds.MinRange, Minds.MaxRange, v => edit.Range = v);
            }
            if (placing && (edit.K is "cone" or "cones"))
                form.Number("gap", "Cone spacing", "m", gap, 1, 12, v => gap = v);
            var row = ConeRow(targets);
            float spacing = row?.spacing ?? 0f;
            if (row != null)
            {
                form.Number("gap", "Cone spacing", "m", spacing, 1, 12, v => spacing = v);
                form.Note("Spacing keeps the first cone in place.");
            }
            if (shotData != null)
                form.Number("time", $"Shot {shot + 1} time", "s", seconds, PackShot.MinTime, PackShot.MaxTime, v => seconds = (int)v, true);

            form.Show(() =>
            {
                var after = Course.CopyItems(targets);
                if (edit?.K == "man" && edit.Pace == Minds.Speed(edit.Ai) && edit.Range == Minds.Range(edit.Ai))
                    edit.Pace = edit.Range = 0;
                if (source != null && !placing) after[0].Set(edit);
                if (row != null && row.Value.spacing != spacing)
                {
                    var (order, start, dir, _) = row.Value;
                    for (int i = 0; i < order.Length; i++)
                    {
                        Vector2 at = start + dir * (i * spacing);
                        after[order[i]].X = Mm(at.x); after[order[i]].Z = Mm(at.y);
                    }
                }
                foreach (var i in after)
                {
                    i.X = Mm(i.X + dx); i.Z = Mm(i.Z + dz);
                    if (!CourseRules.Fits(i)) return "That would put a piece outside the boards.";
                }
                if (after.Where((i, n) => !Same(i, targets[n])).Any() || shotData != null && seconds != shotData.Time)
                {
                    Snap();
                    for (int i = 0; i < after.Count; i++) targets[i].Set(after[i]);
                    if (shotData != null) shotData.Time = seconds;
                    pivot = null;
                }
                if (placing) { template.Set(edit); coneSpacing = gap; }
                return null;
            });
        }

        static bool Same(Item a, Item b) => a.X == b.X && a.Z == b.Z && a.R == b.R && a.V == b.V &&
            a.Length == b.Length && a.Pace == b.Pace && a.Range == b.Range;

        // A row has no separate saved object. Recover its order from the line, independent of click order.
        static (int[] order, Vector2 start, Vector2 dir, float spacing)? ConeRow(List<Item> items)
        {
            if (items.Count < 2 || items.Any(i => i.K != "cone")) return null;
            var points = items.Select(i => new Vector2(i.X, i.Z)).ToArray();
            Vector2 End(Vector2 p) => points.OrderByDescending(q => (q - p).sqrMagnitude).First();
            Vector2 a = End(points[0]), b = End(a);
            if (a.x > b.x || a.x == b.x && a.y > b.y) (a, b) = (b, a);
            Vector2 d = (b - a).normalized;
            float spacing = Mm((b - a).magnitude / (points.Length - 1));
            if (spacing < 1 || spacing > 12 || points.Any(p => Mathf.Abs(Vector2.Dot(p - a, Vector2.Perpendicular(d))) > 0.01f)) return null;
            var order = Enumerable.Range(0, points.Length).OrderBy(n => Vector2.Dot(points[n] - a, d)).ToArray();
            return (order, a, d, spacing);
        }

        static void StageSettings()
        {
            var s = Course.Stage;
            int time = s.Time, reps = s.Reps, touches = s.Dribbles, cones = s.ConeLimit;
            var form = new Form($"Stage {shot + 1} of {Course.Shots.Count}");
            form.Note(s.StageWhy ?? s.Objective);
            var cue = form.Field("cue", "Cue", s.Cue, PackShot.MaxCue);
            form.Number("time", "Time per rep", "s", time, PackShot.MinTime, PackShot.MaxStageTime, v => time = (int)v, true);
            form.Number("reps", "Repetitions", "", reps, 1, PackShot.MaxReps, v => reps = (int)v, true);
            form.Number("dribbles", "Min dribbles", "", touches, 0, PackShot.MaxDribbles, v => touches = (int)v, true);
            form.Number("cones", "Max cone hits", "", cones, -1, Course.MaxItems, v => cones = (int)v, true);
            form.Note("Set cone hits to 0 for a clean run or −1 for no limit. Miss a target and retry that rep.");
            form.Show(() =>
            {
                var text = Course.Clean(cue.value, PackShot.MaxCue);
                bool changed = s.Time != time || s.Reps != reps || s.Dribbles != touches || s.ConeLimit != cones;
                if (changed || text != s.Cue)
                {
                    Snap(Course.Copy(), changed);
                    s.Time = time; s.Reps = reps; s.Dribbles = touches; s.ConeLimit = cones; s.Cue = text;
                }
                return null;
            });
        }

        // Copy a layout, never the original's proof or records. A shot pack has an implicit goal.
        static void ImportStage()
        {
            parameters = new VisualElement { name = "Parameters" };
            Fill(parameters);
            parameters.style.backgroundColor = new Color(0, 0, 0, 0.22f);
            parameters.style.justifyContent = Justify.Center;
            parameters.style.alignItems = Align.Center;
            var panel = new VisualElement();
            panel.style.width = 410 * K;
            panel.style.maxHeight = 450 * K;
            panel.style.paddingLeft = panel.style.paddingRight = panel.style.paddingTop = panel.style.paddingBottom = 12 * K;
            panel.style.backgroundColor = Panel;
            parameters.Add(panel);
            Menu.Text(panel, Px(18), Menu.Ink, true).text = "COPY A LAYOUT";
            var list = new ScrollView(ScrollViewMode.Vertical);
            list.style.flexShrink = 1;
            panel.Add(list);
            foreach (var file in Courses.Mine)
            {
                var c = file.Course;
                for (int n = 0; n < (c.Shots?.Count ?? 1); n++)
                {
                    var source = c.Multi ? c.Shots[n] : null;
                    if ((c.IsPack ? source.Why : c.IsDrill ? source.StageWhy : c.Why) != null) continue;
                    string label = c.Name + (c.IsPack ? $"   ·   Shot {n + 1}" : c.IsDrill ? $"   ·   Stage {n + 1}" : "");
                    var b = Menu.SmallButton(label, () =>
                    {
                        var stage = source?.Copy() ?? PackShot.Stage();
                        if (source == null) stage.Items = Course.CopyItems(c.Items);
                        if (c.IsPack) stage.Items.Add(new Item("goal", CourseRules.GoalX, 0));
                        stage.Done = false;
                        if (stage.Cue.Length == 0) stage.Cue = Course.Clean(c.Tip, PackShot.MaxCue);
                        CloseParameters();
                        UseSetup(stage);
                    });
                    b.name = "Import-" + list.contentContainer.childCount;
                    list.Add(b);
                }
            }
            if (list.contentContainer.childCount == 0) Menu.Text(panel, Px(16), Menu.Ink).text = "No complete layouts in Mine yet.";
            panel.Add(Menu.SmallButton("CANCEL", CloseParameters));
            view.Add(parameters);
        }

        static void Details()
        {
            var c = Course;
            var form = new Form(c.IsDrill ? "Drill details" : c.IsPack ? "Pack details" : "Course details");
            var name = form.Field("name", "Name", c.Name, Course.MaxName);
            var tipField = form.Field("tip", "Tip", c.Tip, Course.MaxTip);
            int gold = c.Gold, silver = c.Silver;
            if (!c.IsPack)
            {
                form.Note(c.Time > 0 ? $"Your finish was {c.Time:0.0} s." : "Leave both targets at 0 to set them after your first finish.");
                form.Number("gold", "Gold under", "s", gold, 0, 3000, v => gold = (int)v, true);
                form.Number("silver", "Silver under", "s", silver, 0, 3600, v => silver = (int)v, true);
            }
            form.Show(() =>
            {
                string title = Course.Clean(name.value, Course.MaxName), cue = Course.Clean(tipField.value, Course.MaxTip);
                if (title.Length == 0) return "Enter a name.";
                if (!c.IsPack && (gold != 0 || silver != 0 || c.Time > 0) && (gold < 1 || silver <= gold))
                    return "Gold must be positive and faster than silver.";
                if (!c.IsPack && gold < Mathf.CeilToInt(c.Time)) return "Gold cannot be faster than your finish.";
                if (title == c.Name && cue == c.Tip && gold == c.Gold && silver == c.Silver) return null;
                Snap(c.Copy(), layoutChanged: false);
                c.Name = title; c.Tip = cue; c.Gold = gold; c.Silver = silver;
                return null;
            });
        }
    }
}
