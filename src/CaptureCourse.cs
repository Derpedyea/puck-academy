// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using Key = UnityEngine.InputSystem.Key;

namespace PuckControl
{
    /// <summary>The course builder's pictures: the pieces on the shelf (assets/pieces), and a walk through building,
    /// testing and the Courses tab by clicking what a player clicks.</summary>
    internal sealed partial class Capture
    {
        /// <summary>One transparent picture per piece: taken on black and on white, the difference is how see-through it is.</summary>
        IEnumerator PieceShots()
        {
            const int w = 232, h = 160, big = 4;
            var f = CourseRules.MakeFrame();
            var lens = new GameObject("PC_PieceCam").AddComponent<Camera>();
            lens.enabled = false;
            lens.clearFlags = CameraClearFlags.SolidColor;
            lens.cullingMask = 1 << 31;
            var rt = new RenderTexture(w * big, h * big, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            foreach (var k in Kinds.All.ToList())
            {
                var root = Pieces.Root("PC_Piece", f);
                // The goal piece is just a light across a real net. Frame the net too, without
                // cloning the arena's static batches. The mesh and cloth are different renderer types.
                var net = new Dictionary<GameObject, int>();
                if (k.AtNet)
                {
                    root.SetPositionAndRotation(f.P(0f, -CourseRules.GoalX), Quaternion.LookRotation(-f.F));
                    var goal = Object.FindObjectsByType<Goal>().OrderBy(g => (g.transform.position - root.position).sqrMagnitude).First();
                    foreach (var r in goal.GetComponentsInChildren<Renderer>())
                        if (r.enabled && r.sharedMaterial) net[r.gameObject] = r.gameObject.layer;
                }
                foreach (var i in k.Parts != null ? Course.CopyItems(k.Parts.ToList()) : new List<Item> { new Item(k.Id, 0f, 0f) }) Pieces.Build(i, root);
                if (k.Id == "passer") root.Find("puck/arrow").gameObject.SetActive(false);
                foreach (var t in root.GetComponentsInChildren<Transform>())
                {
                    t.gameObject.layer = 31;
                    if (k.Parts != null && t.name == "cone" && t.parent.name != "cone") t.localScale *= 2.8f;   // or they're dots at this size
                    if (k.Id == "tires" && t.name == "tire") t.localScale *= 2.25f;
                }
                yield return null;
                var points = new List<Vector3>();
                Vector3 Corner(Bounds b, int n) => b.center + Vector3.Scale(b.extents,
                    new Vector3((n & 1) * 2 - 1, (n & 2) - 1, (n & 4) / 2 - 1));
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
                {
                    var b = r.localBounds;
                    for (int n = 0; n < 8; n++)
                        points.Add(r.transform.TransformPoint(Corner(b, n)));
                }
                foreach (var go in net.Keys)
                {
                    var b = go.GetComponent<Renderer>().bounds;
                    for (int n = 0; n < 8; n++)
                        points.Add(Corner(b, n));
                }
                Vector3 at = root.InverseTransformPoint(points.Aggregate(Vector3.zero, (a, p) => a + p) / points.Count);
                at = new Vector3(at.z, at.y, at.x);
                float lo = 1f, hi = 200f, az = k.AtNet ? -2.52f : -2.2f;
                for (int n = 0; n < 60; n++)
                {
                    // centre what's in the picture, then get as close as it fits
                    float d = n < 30 ? 60f : (lo + hi) / 2f;
                    Builder.Aim(lens, root, at, az, 0.52f, d, 14f, (float)w / h, 0f);
                    var m = lens.projectionMatrix * lens.worldToCameraMatrix;
                    var on = points.Select(p => m.MultiplyPoint(p)).ToList();
                    float x0 = on.Min(p => p.x), x1 = on.Max(p => p.x), y0 = on.Min(p => p.y), y1 = on.Max(p => p.y);
                    if (n < 30)
                    {
                        Vector3 move = lens.cameraToWorldMatrix.MultiplyVector(new Vector3((x0 + x1) / 2f * w / h, (y0 + y1) / 2f, 0f)) * (Mathf.Tan(7f * Mathf.Deg2Rad) * d);
                        move = root.InverseTransformDirection(move);
                        at += new Vector3(move.z, move.y, move.x);
                    }
                    else if (x1 - x0 < 1.84f && y1 - y0 < 1.84f) hi = d;
                    else lo = d;
                }
                Builder.Aim(lens, root, at, az, 0.52f, hi, 14f, (float)w / h, 0f);
                lens.targetTexture = rt;
                Color32[] On(Color c)
                {
                    lens.backgroundColor = c;
                    try
                    {
                        foreach (var go in net.Keys) go.layer = 31;
                        lens.Render();
                    }
                    finally { foreach (var pair in net) pair.Key.layer = pair.Value; }
                    var t = Read(rt); var px = t.GetPixels32(); Destroy(t); return px;
                }
                On(Color.black); yield return null;   // new pieces can miss their first picture
                var black = On(Color.black); var white = On(Color.white);
                lens.targetTexture = null;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                var small = new Color32[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float r = 0, g = 0, b = 0, a = 0;
                        for (int n = 0; n < big * big; n++)
                        {
                            int q = (y * big + n / big) * w * big + x * big + n % big;
                            a += 255f - Mathf.Clamp(((white[q].r - black[q].r) + (white[q].g - black[q].g) + (white[q].b - black[q].b)) / 3f, 0f, 255f);
                            r += black[q].r; g += black[q].g; b += black[q].b;
                        }
                        if (a < big * big) continue;
                        byte B(float v) => (byte)Mathf.Clamp(v / a * 255f, 0f, 255f);
                        small[y * w + x] = new Color32(B(r), B(g), B(b), (byte)(a / (big * big)));
                    }
                // A pale rim keeps dark rubber legible on the charcoal shelf.
                if (k.Id is "tire" or "tires")
                    for (int n = 0; n < small.Length; n++)
                    {
                        if (small[n].a > 0) continue;
                        for (int dy = -3; dy <= 3; dy++)
                            for (int dx = -3; dx <= 3; dx++)
                            {
                                int j = n + dy * w + dx;
                                if (dx * dx + dy * dy <= 10 && j >= 0 && j < small.Length && small[j].a > 200)
                                    small[n] = new Color32(226, 235, 244, 170);
                            }
                    }
                tex.SetPixels32(small); tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, k.Id + ".png"), tex.EncodeToPNG());
                Destroy(tex); Destroy(root.gameObject);
            }
            Destroy(lens.gameObject); Destroy(rt);
        }

        static void Click(VisualElement b)
        {
            var picked = b?.panel.Pick(b.worldBound.center);
            bool lands = picked != null && (picked == b || b.Contains(picked));
            Log($"click {b?.name}: {(lands ? "lands" : "BLOCKED by " + (picked?.name ?? "nothing"))}");
            if (b == null) return;
            using var e = NavigationSubmitEvent.GetPooled();
            e.target = b; b.SendEvent(e);
        }

        static void Mouse(EventType type, Vector2 at, int button = 0, bool shift = false, VisualElement target = null)
        {
            var e = new Event { type = type, mousePosition = at, button = button, clickCount = 1, modifiers = shift ? EventModifiers.Shift : EventModifiers.None };
            EventBase p = type == EventType.MouseDown ? PointerDownEvent.GetPooled(e) : type == EventType.MouseUp ? PointerUpEvent.GetPooled(e) : (EventBase)PointerMoveEvent.GetPooled(e);
            target ??= Builder.Catcher;
            using (p) { p.target = target; target.SendEvent(p); }
        }

        // Allow a pixel of rounding when the game scales the panel.
        static bool StackedShelf()
        {
            Rect[] Bounds(string name) => Builder.Root.Q(name)?.Children().Select(b => b.worldBound).ToArray() ?? System.Array.Empty<Rect>();
            var tabs = Bounds("ShelfTabs");
            var pieces = Bounds("ShelfPieces");
            if (tabs.Length == 0 || pieces.Length == 0) return false;
            bool Near(float a, float b) => Mathf.Abs(a - b) <= Builder.Root.worldBound.width / W + 0.001f;
            float gap = pieces[0].yMin - tabs[0].yMax;
            bool Even(Rect[] row)
            {
                for (int i = 1; i < row.Length; i++)
                    if (!Near(row[i].width, row[0].width) || !Near(row[i].height, row[0].height) ||
                        !Near(row[i].y, row[0].y) || !Near(row[i].xMin - row[i - 1].xMax, gap)) return false;
                return true;
            }
            return gap > 0 && Even(tabs) && Even(pieces) &&
                Near(pieces[0].xMin, tabs[0].xMin) && Near(pieces.Last().xMax, tabs.Last().xMax);
        }

        /// <summary>Editing with the mouse. The ice you grab has to stay under the cursor.</summary>
        IEnumerator EditShots(Runner run)
        {
            IEnumerator Wait(float s) { for (float t = 0; t < s; t += Time.unscaledDeltaTime) yield return null; }
            for (float t = 0; t < 4f && !View.Courses; t += Time.unscaledDeltaTime) yield return null;
            IEnumerator DragTo(Vector2 from, Vector2 to, int button = 0)
            {
                Mouse(EventType.MouseMove, from); yield return null;
                Mouse(EventType.MouseDown, from, button); yield return null;
                for (int n = 1; n <= 10; n++) { Mouse(EventType.MouseDrag, Vector2.Lerp(from, to, n / 10f), button); yield return null; }
                Mouse(EventType.MouseUp, to, button); yield return null;
            }

            var c = new Course { Name = "Edit" };
            Builder.Open(c, "walls");
            yield return Wait(0.6f);
            foreach (var by in new[] { new Vector2(200f, 0f), new Vector2(0f, 120f) })
            {
                Builder.TestLook(-2f, 0.74f, 60f, Vector3.zero);
                yield return null;
                Vector2 from = Builder.ScreenOf(0f, 0f, 0f);
                yield return DragTo(from, from + by, 1);
                yield return Wait(0.5f);
                Vector2 now = Builder.ScreenOf(0f, 0f, 0f);
                Log($"grabbed the ice and dragged {by}: it moved {now - from}");
            }

            (Vector3, Vector3) none = (Rink.Center + Vector3.up * 8f, Rink.Center + Vector3.forward);
            Vector2 On(float x, float z) => Builder.ScreenOf(x, 0f, z);
            void Is(bool ok, string what) => Log($"{(ok ? "ok" : "WRONG")}: {what}");
            string All() => string.Join(" ", Builder.Course.Items.Select(i => $"{i.K}({i.X:0.##},{i.Z:0.##},{i.R}{(i.Ai > 0 ? " ai" + i.Ai : "")})"));
            int Many() => Builder.Course.Items.Count;
            IEnumerator Tool(string tab, string id) { Click(Builder.Root.Q<Button>("Shelf-tab-" + tab)); yield return null; Click(Builder.Root.Q<Button>("Shelf-" + id)); yield return Wait(0.1f); }
            IEnumerator Press(string button) { Click(Builder.Root.Q<Button>(button)); yield return Wait(0.1f); }
            IEnumerator Tap(Vector2 at, bool shift = false, int button = 0)
            {
                Mouse(EventType.MouseMove, at); yield return null;
                Mouse(EventType.MouseDown, at, button, shift); yield return null;
                Mouse(EventType.MouseUp, at, button, shift); yield return null;
            }
            // holds the button at the end, for a picture
            IEnumerator Pull(Vector2 from, Vector2 to)
            {
                Mouse(EventType.MouseMove, from); yield return null;
                Mouse(EventType.MouseDown, from); yield return null;
                for (int n = 1; n <= 10; n++) { Mouse(EventType.MouseDrag, Vector2.Lerp(from, to, n / 10f)); yield return null; }
                yield return Wait(0.2f);
            }
            IEnumerator Let(Vector2 at) { Mouse(EventType.MouseUp, at); yield return Wait(0.1f); }
            Builder.TestLook(-2f, 0.74f, 60f, Vector3.zero); yield return null;

            yield return Press("Shelf-tab-route");
            Is(StackedShelf(), "course shelf stacks tabs above pieces with even buttons and gaps");
            Is(Builder.Root.Q<Button>("Shelf-tab-route").worldBound.xMin >= 0 &&
                Builder.Root.Q<Button>("Shelf-goal").worldBound.xMax <= Builder.Root.worldBound.xMax, "route shelf fits the screen");
            yield return Shot("route", none, through: Stage.Cam);
            var tabBar = Builder.Root.Q("ShelfTabs").worldBound;
            yield return Press("Shelf-tab-sets");
            var sets = Builder.Root.Q("ShelfPieces").worldBound;
            Is(StackedShelf() && Builder.Root.Q("ShelfTabs").worldBound == tabBar &&
                Builder.Root.panel.Pick(new Vector2(tabBar.xMin + 10, sets.center.y)) == Builder.Root.Q<Button>("Shelf-snake") &&
                Builder.Root.panel.Pick(new Vector2(tabBar.xMax - 10, sets.center.y)) == Builder.Root.Q<Button>("Shelf-chicane"),
                "Sets fills the dock with clickable pieces and keeps the tabs fixed");
            yield return Shot("sets", none, through: Stage.Cam);

            // A pattern places editable pieces, and a single undo lifts the whole pattern.
            Builder.TestLook(-2f, 0.74f, 33f, Vector3.zero); yield return null;
            yield return Tool("gear", "tires"); yield return Tap(On(-4, -4));
            yield return Tool("gear", "bars"); yield return Tap(On(-5, 3));
            yield return Tool("gear", "triangle"); yield return Tap(On(4, 3));
            yield return Tool("gear", "rebound"); yield return Tap(On(8, -3));
            Builder.Cancel(); yield return Wait(0.2f);
            Is(Many() == 11 && Course.FromCode(c.ToCode())?.Key == c.Key, "gear patterns expand and round trip: " + All());
            yield return Shot("gear", none, through: Stage.Cam);
            for (int i = 0; i < 4; i++) yield return Press("Builder-undo");
            Is(Many() == 0, "one undo per gear pattern");
            yield return Tool("gear", "tire"); yield return DragTo(On(-4, 0), On(4, 0));
            Builder.Cancel(); yield return Tap(On(0, 0));
            Is(Many() == 3 && Builder.Root.Q<Button>("Builder-del").enabledSelf, "drag a tire row and select through the centre");
            yield return Press("Builder-undo");
            Builder.TestLook(-2f, 0.74f, 60f, Vector3.zero); yield return null;

            // a row of walls, and one that goes on from its end at an angle
            yield return Tool("walls", "wall");
            yield return Pull(On(-10f, -6f), On(8f, -6f));
            yield return Shot("1-row", none, through: Stage.Cam);
            yield return Let(On(8f, -6f));
            Is(Many() == 6, $"a row of 6 walls: {All()}");
            yield return Pull(On(8f, -6f), On(14f, 0f));
            yield return Shot("2-row-corner", none, through: Stage.Cam);
            yield return Let(On(14f, 0f));
            Is(Many() == 9, $"3 more at 45 degrees: {All()}");
            // over the same spot again: nothing twice
            yield return Pull(On(-10f, -6f), On(8f, -6f)); yield return Let(On(8f, -6f));
            Is(Many() == 9, $"the same row again adds nothing: {Many()}");
            // a curve near the other end joins on to it
            yield return Tool("walls", "curve");
            Mouse(EventType.MouseMove, On(-11.5f, -5f)); yield return Wait(0.3f);
            yield return Shot("3-curve-joins", none, through: Stage.Cam);
            yield return Tap(On(-11.5f, -5f));
            Is(Many() == 10, $"curve: {All()}");
            yield return Press("Builder-undo");
            Is(Many() == 9, $"one undo: {Many()}");
            yield return Press("Builder-undo"); yield return Press("Builder-undo");
            Is(Many() == 0, $"a row is one undo: {Many()}");
            yield return Press("Builder-redo"); yield return Press("Builder-redo"); yield return Press("Builder-redo");
            Is(Many() == 10, $"redo: {Many()}");

            // a row of cones
            yield return Tool("cones", "cone");
            yield return Pull(On(-9f, 6f), On(6f, 6f)); yield return Let(On(6f, 6f));
            Is(Many() == 16, $"6 cones: {All()}");

            // defenders, each with something to do
            for (int m = 0; m < Minds.Names.Length; m++)
            {
                yield return Tool("cones", "man");
                yield return Press("Hint-mind" + m);
                if (m == 1) { Mouse(EventType.MouseMove, On(-9f + 6f * m, 1f)); yield return Wait(0.3f); yield return Shot("4-defender-tool", none, through: Stage.Cam); }
                yield return Tap(On(-9f + 6f * m, 1f));
            }
            Is(Enumerable.SequenceEqual(Builder.Course.Items.Where(i => i.K == "man").Select(i => i.Ai), new[] { 0, 1, 2, 3 }), $"defenders: {All()}");
            yield return Tap(On(0f, 14f), button: 1);

            // pick several: a box, Shift+click, then all of them at once
            Vector2 corner = new Vector2(On(-9f, 1f).x - 110f, On(-9f, 6f).y + 30f), across = new Vector2(On(9f, 1f).x + 40f, On(9f, 1f).y - 60f);
            yield return Pull(corner, across);
            yield return Shot("5-box", none, through: Stage.Cam);
            yield return Let(across);
            yield return Shot("6-picked", none, through: Stage.Cam);
            string was = All();
            yield return Pull(On(-9f, 1f), On(-6f, 4f));
            yield return Let(On(-6f, 4f));
            Is(Builder.Course.Items.Count(i => i.K == "cone" && i.Z == 9f || i.K == "man" && i.Z == 4f) == 10 && Many() == 20, $"moved together: {All()}");
            yield return Press("Builder-undo");
            Is(All() == was, "one undo puts them back");
            yield return Tap(On(-9f, 1f)); yield return Tap(On(-3f, 1f), true); yield return Tap(On(3f, 1f), true); yield return Wait(0.1f);
            yield return Press("Hint-mind3");
            Is(Builder.Course.Items.Count(i => i.Ai == 3) == 4, $"Shift+click three and set them all: {All()}");
            yield return Shot("7-shift-click", none, through: Stage.Cam);
            yield return Press("Builder-undo");
            Is(All() == was, "one undo for all three");

            // turn, copy and delete a group
            Builder.TestPick(Builder.Course.Items.Where(i => i.K == "wall").ToArray()); yield return Wait(0.1f);
            yield return Press("Builder-turn"); yield return Press("Builder-turn");
            yield return Shot("8-turned", none, through: Stage.Cam);
            Is(Many() == 20 && Course.FromCode(Builder.Course.ToCode()) != null, $"turned: {All()}");
            yield return Press("Builder-undo"); yield return Press("Builder-undo");
            Is(All() == was, "two undos turn them back");
            Builder.TestPick(Builder.Course.Items.Where(i => i.K == "wall").ToArray()); yield return Wait(0.1f);
            yield return Press("Builder-copy");
            Mouse(EventType.MouseMove, On(0f, 7.5f)); yield return Wait(0.3f);
            yield return Shot("9-copies", none, through: Stage.Cam);
            yield return Tap(On(0f, 7.5f));
            Is(Many() == 29, $"9 walls copied: {Many()}");
            yield return Tap(On(0f, 14f), button: 1);

            // off the ice doesn't go
            Builder.TestPick(Builder.Course.Items.Where(i => i.K == "cone").ToArray()); yield return Wait(0.1f);
            string here = All();
            yield return Pull(On(0f, 6f), On(0f, 30f));
            yield return Shot("10-off-the-ice", none, through: Stage.Cam);
            yield return Let(On(0f, 30f));
            Is(Course.FromCode(Builder.Course.ToCode()) != null, "what's left still reads back");
            Log($"dragged off: {(All() == here ? "stayed" : "went as far as it fits")}");
            Builder.TestPick(Builder.Course.Items.Where(i => i.K == "cone").ToArray()); yield return Wait(0.1f);
            yield return Press("Builder-del");
            Is(Many() == 23, $"deleted 6: {Many()}");

            // the keys
            var kb = UnityEngine.InputSystem.Keyboard.current ?? UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            IEnumerator Keys(params UnityEngine.InputSystem.Key[] keys)
            {
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState(keys)); yield return Wait(0.1f);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState()); yield return Wait(0.1f);
            }
            yield return Keys(UnityEngine.InputSystem.Key.LeftCtrl, UnityEngine.InputSystem.Key.A);
            yield return Keys(UnityEngine.InputSystem.Key.Delete);
            Is(Many() == 0, $"Ctrl+A, Delete: {Many()}");
            yield return Keys(UnityEngine.InputSystem.Key.LeftCtrl, UnityEngine.InputSystem.Key.Z);
            Is(Many() == 23, $"Ctrl+Z: {Many()}");
            foreach (var (key, way) in new[] { (UnityEngine.InputSystem.Key.W, new Vector2(0f, 1f)), (UnityEngine.InputSystem.Key.S, new Vector2(0f, -1f)), (UnityEngine.InputSystem.Key.A, new Vector2(1f, 0f)), (UnityEngine.InputSystem.Key.D, new Vector2(-1f, 0f)) })
            {
                Builder.TestLook(-2f, 0.74f, 60f, Vector3.zero);
                yield return null;
                Vector2 from = On(0f, 0f);
                yield return Keys(key);
                yield return Wait(0.5f);
                Vector2 by = On(0f, 0f) - from;
                Is(by.magnitude > 10f && Vector2.Angle(by, way) < 3f, $"{key}: the ice moved {by}");
            }
            // The camera tools use left drag without changing the course.
            yield return Press("Builder-pan");
            Vector2 origin = On(0, 0), delta = new Vector2(92, 54);
            yield return DragTo(origin, origin + delta);
            Is(Vector2.Distance(On(0, 0), origin + delta) < 1 && Many() == 23, "left-drag pan");
            yield return Press("Builder-orbit");
            Vector2 off = On(10, 0);
            yield return DragTo(origin, origin + delta);
            yield return Wait(0.3f);
            Is(Vector2.Distance(On(10, 0), off) > 10 && Many() == 23, "left-drag orbit");
            yield return Press("Builder-home");
            yield return Keys(Key.V);
            yield return Press("Shelf-tab-route");
            yield return Keys(Key.Digit2);
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.Space));
            yield return Wait(0.1f);
            origin = On(0, 0);
            yield return DragTo(origin, origin + delta);
            yield return Keys();
            Is(Many() == 23 && Vector2.Distance(On(0, 0), origin + delta) < 1, "Space pans without placing a gate");
            yield return Tap(On(0, 0));
            Is(Many() == 24 && c.Items.Last().K == "gate", "2 picks Gate on Route");
            yield return Press("Builder-select");
            yield return Press("Builder-home");
            yield return Keys(Key.F1);
            Is(Builder.Root.Q("Builder-help") == null && Builder.Root.Q("Controls") == null, "no controls button or overlay in the editor");
            Builder.Close();

            Menu.Tab = MenuTab.Options;
            Menu.Open();
            yield return Wait(0.5f);
            var options = Menu.Root.Q<ScrollView>();
            options.verticalScroller.value = options.verticalScroller.highValue;
            yield return null;
            Is(options.Query<Label>().ToList().Any(l => l.text == "Shift+click or drag a box"), "editor controls in Options");
            yield return Shot("11-controls", none);
            Menu.Close();

            TextField Field(string id) => Builder.Root.Q<TextField>("Param-" + id);
            void Enter(string id, string value) => Field(id).value = value;
            var custom = new Course { Name = "Passing lanes" };
            Builder.Open(custom, "walls");
            yield return Wait(0.4f);
            yield return Press("Builder-details");
            Enter("name", "Quick turns"); Enter("tip", "Keep the puck close");
            Enter("gold", "42"); Enter("silver", "41");
            yield return Press("Param-Apply");
            Is(custom.Name == "Passing lanes" && Field("gold") != null, "invalid medal times keep the entire draft");
            Enter("silver", "55");
            yield return Shot("params-details", none, through: Stage.Cam);
            yield return Press("Param-Apply");
            Is(custom.Name == "Quick turns" && custom.Gold == 42 && custom.Silver == 55, "course details applied");
            yield return Press("Builder-undo");
            Is(custom.Name == "Passing lanes" && custom.Gold == 0, "undo course details");
            yield return Press("Builder-redo");
            yield return Tool("walls", "wall");
            yield return Keys(Key.P);
            Builder.Root.Q<SliderInt>("Param-length-slider").value = 4500;
            Is(Field("length").value == "4.5", "length slider updates the draft");
            yield return Press("Param-Apply");
            yield return DragTo(On(-9f, -6f), On(9f, -6f));
            Is(custom.Items.Count == 4 && custom.Items.All(i => i.Width == 4.5f), "custom wall row");
            yield return Press("Builder-select");
            Builder.TestPick(custom.Items.Last()); yield return Wait(0.2f);
            yield return Press("Hint-tune");
            Enter("x", "45"); Enter("length", "7.25");
            yield return Press("Param-Apply");
            Is(Field("x") != null && custom.Items.Last().Width == 4.5f, "wall beyond boards rejected");
            var issue = Builder.Root.Q<Label>("Param-error");
            Is(issue.resolvedStyle.display == DisplayStyle.Flex && issue.text.Contains("boards"), "out-of-bounds reason stays visible");
            yield return Shot("params-error", none, through: Stage.Cam);
            Enter("x", "10,25"); Enter("angle", "-90");
            using (var key = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, keyCode = KeyCode.Return }))
            {
                key.target = Field("angle");
                Field("angle").SendEvent(key);
            }
            yield return Wait(0.2f);
            Is(custom.Items.Last().Width == 7.25f && custom.Items.Last().X == 10.25f && custom.Items.Last().R == 270, "length and signed angle applied");
            yield return Tool("walls", "wall");
            yield return Tap(On(15.4f, -6f));
            Is(Mathf.Abs(custom.Items.Last().X - 15.375f) < 0.01f, "next wall snaps to the resized end");
            yield return Tool("cones", "cone");
            yield return Press("Hint-tune");
            Enter("gap", "2"); yield return Press("Param-Apply");
            yield return DragTo(On(-6f, 6f), On(6f, 6f));
            var cones = custom.Items.FindAll(i => i.K == "cone");
            Is(cones.Count == 7, "two metre spacing makes seven cones");
            yield return Press("Builder-select");
            Builder.TestPick(cones.ToArray()); yield return Wait(0.2f);
            yield return Press("Hint-tune");
            Enter("gap", "2.5"); yield return Press("Param-Apply");
            Is(cones.Last().X == 9 && cones.First().X == -6, "respace a selected row");
            Builder.Close();

            var pack = Course.NewPack("Quick release");
            Builder.Open(pack, "shot", "start");
            yield return Wait(0.5f);
            Is(StackedShelf(), "shot pack fills the dock with even buttons and gaps");
            yield return Shot("12-setup", none, through: Stage.Cam);
            yield return Press("Hint-cross");
            Is(pack.Shots[0].Puck?.V > 0f, "cross-slot pass");
            yield return null; yield return null;   // let UI Toolkit lay out the new buttons
            yield return Press("Hint-mirror");
            Is(pack.Shots.Count == 2 && pack.Start.Z == 4f, "mirrored shot");
            yield return Press("Shot-add");
            yield return Press("Hint-pressure");
            Is(pack.Items.Any(i => i.Ai == Minds.Chase), "back pressure");
            yield return Press("Hint-earlier");
            Is(pack.Shots[1].Items == pack.Items && pack.Shots[1].Time == 4, "shot moved earlier");
            yield return Press("Builder-undo");
            Is(pack.Shots[2].Items == pack.Items && pack.Shots[2].Time == 4, "undo shot move");
            yield return Wait(0.3f);
            yield return Shot("13-progression", none, through: Stage.Cam);
            yield return Keys(Key.PageUp);
            Is(pack.Items == pack.Shots[1].Items, "page up picks previous shot");
            yield return Keys(Key.PageDown);
            Is(pack.Items == pack.Shots[2].Items, "page down picks next shot");
            var timer = Builder.Root.Q<SliderInt>("Hint-time-slider");
            var thumb = timer.Q("unity-dragger");
            Vector2 start = thumb.worldBound.center;
            var hit = timer.panel.Pick(start);
            Is(timer.Contains(hit) && thumb.worldBound.height > 0, "timer thumb visible and clickable");
            Mouse(EventType.MouseDown, start, target: hit); yield return null;
            var end = timer.worldBound.center;
            for (int i = 1; i <= 5; i++)
            {
                Mouse(EventType.MouseDrag, Vector2.Lerp(start, end, i / 5f), target: hit);
                yield return null;
            }
            Is(timer.value == 11 && Builder.Root.Q<TextField>("Hint-time").value == "11", "drag updates timer readout");
            Mouse(EventType.MouseUp, end, target: hit); yield return Wait(0.2f);
            Is(pack.Shots[2].Time == 11, "timer commits on release");
            yield return Press("Builder-undo");
            Is(pack.Shots[2].Time == 4 && pack.Shots[2].Puck.Z == 9, "one undo restores the timer after dragging");
            var mirror = Builder.Root.Q<Button>("Hint-mirror");
            mirror.Focus();
            yield return Wait(0.2f);
            var tip = Builder.Root.Q<Label>("ToolTip");
            Is(tip.resolvedStyle.display == DisplayStyle.Flex && tip.text == "Mirror copy" &&
                !tip.worldBound.Overlaps(mirror.worldBound), "focused mirror icon has a visible hint");
            yield return Shot("13-mirror", none, through: Stage.Cam);
            // An editor puck should use the same rubber as a live puck, without its height
            // indicator. Including that plane makes the shelf camera frame a ten metre object.
            var puckMeshes = Game.PuckPrefab.GetComponentsInChildren<MeshFilter>(true).Select(m => m.sharedMesh).ToList();
            var preview = GameObject.Find("PC_Builder").GetComponentsInChildren<MeshFilter>()
                .Where(m => puckMeshes.Contains(m.sharedMesh)).ToArray();
            Is(preview.Length == 1 && preview[0].GetComponent<MeshRenderer>().bounds.size.magnitude < 0.5f &&
                !preview[0].GetComponentInParent<Rigidbody>(), "native puck mesh without the extra shadow or physics");
            yield return Tool("shot", "puck"); yield return Tap(On(26, 6));
            Is(pack.Shots[2].Puck?.V == 0, "puck tool replaces a feed with a stationary puck");
            yield return Tool("shot", "passer"); yield return Tap(On(24.1f, 7.1f));
            var placed = pack.Shots[2].Puck;
            Is(placed?.V == 10 && placed.R == pack.Shots[2].PassAngle(placed) && pack.Items.Count(i => i.K == "puck") == 1,
                "one passer aimed at the blade from the snapped position");
            yield return Shot("passer", none, through: Stage.Cam);
            yield return Press("Builder-undo"); yield return Press("Builder-undo");
            var feed = pack.Shots[2].Puck;
            yield return Tap(On(feed.X, feed.Z));
            int angle = feed.R;
            yield return Press("Builder-turn");
            Is(feed.R != angle, "turned feed");
            yield return Press("Hint-aim");
            Is(feed.R == angle, "aimed at blade again");
            yield return Shot("14-aim", none, through: Stage.Cam);
            var speed = Builder.Root.Q<TextField>("Hint-speed");
            speed.Focus(); yield return null;
            speed.value = "42,7";
            Is(Builder.Root.Q<SliderInt>("Hint-speed-slider").value == 427, "typed pass speed moves the thumb");
            using (var e = KeyDownEvent.GetPooled('\n', KeyCode.Return, EventModifiers.None))
            {
                e.target = speed;
                speed.SendEvent(e);
            }
            yield return Wait(0.2f);
            Is(Mathf.Abs(feed.V * 3.6f - 42.7f) < 0.01f && !Builder.FormOpen, "Enter commits exact pass speed");
            yield return Press("Builder-backturn");
            yield return Press("Builder-turn");
            Is(feed.R == angle, "opposite turns cancel");
            yield return Press("Builder-focus");
            yield return Wait(0.5f);
            Is(Mathf.Abs(On(feed.X, feed.Z).x - Builder.Root.layout.width / 2) < 3, "frame the selected puck");
            yield return Press("Hint-tune");
            Enter("speed", "NaN"); Enter("time", "7");
            yield return Press("Param-Apply");
            Is(Field("speed") != null && pack.Shots[2].Time == 4, "bad speed does not partly apply shot time");
            Enter("speed", "43"); Enter("z", "7.5");
            yield return Keys(Key.Digit1);
            Is(Field("speed") != null && Builder.Root.Q<Button>("Builder-del").enabledSelf, "number keys stay in the form");
            Is(Builder.Root.Q("Param-error").resolvedStyle.display == DisplayStyle.None, "correction clears old validation");
            yield return Shot("params-puck", none, through: Stage.Cam);
            yield return Press("Param-Apply");
            Is(Mathf.Abs(feed.V * 3.6f - 43) < 0.01f && feed.Z == 7.5f && pack.Shots[2].Time == 7, "pass speed, position and timer applied");
            yield return Press("Builder-undo");
            Is(pack.Shots[2].Time == 4 && pack.Shots[2].Puck.Z == 9, "one undo restores all parameters");
            yield return Press("Builder-home");
            var defender = pack.Items.First(i => i.K == "man");
            Builder.TestPick(defender); yield return Wait(0.2f);
            yield return Press("Hint-tune");
            Enter("range", "8"); Enter("pace", "4.25");
            yield return Shot("params-defender", none, through: Stage.Cam);
            yield return Press("Param-Apply");
            var saved = Course.FromCode(pack.ToCode())?.Shots[2].Items.First(i => i.K == "man");
            Is(saved?.Range == 8 && saved.Pace == 4.25f, "defender settings saved");
            yield return null; yield return null;  // the new selection toolbar must have completed layout
            yield return Press("Hint-tune");
            Enter("pace", "3"); yield return Press("Param-Cancel");
            Is(defender.Speed == 4.25f, "cancel discards changes");
            Builder.Close();
            if (!View.StartCourse(pack, null, out var error)) { Log("WRONG: " + error); yield break; }
            yield return Wait(0.5f);
            View.Request("example");
            yield return Wait(0.5f);
            var skater = bot.PlayerBody.transform;
            Is(View.Shooting.Repeating, "loop this shot");
            yield return Shot("15-repeat", (skater.position - skater.forward * 5f + Vector3.up * 3.2f + skater.right * 1.5f, skater.position + skater.forward * 8f));
            for (float t = 0; t < 10f && View.Shooting.State != RunState.Result; t += Time.unscaledDeltaTime) yield return null;
            Is(View.Shooting.State == RunState.Result, "practice attempt ended");
            yield return Wait(1.4f);
            Is(View.Shooting.State == RunState.Ready && View.Shooting.PackShot == 0 && View.Shooting.Results.Count == 0, "same shot ready again, no result recorded");
            Modes.Stop();
            yield return Wait(0.5f);

            var kit = new GameObject("gear").transform;
            kit.position = new Vector3(6, Rink.IceY, -10);
            Pieces.Build(new Item("deke", 0, -2.4f, 12), kit);
            Pieces.Build(new Item("tire", -0.9f, 0), kit);
            Pieces.Build(new Item("rebound", 0, 2.35f, -15), kit);
            yield return Shot("gear-ice", (kit.position + new Vector3(0.45f, 1.9f, -4.2f), kit.position), hideBot: true, noHud: true);
            Object.Destroy(kit.gameObject);

            // the defenders on the ice, as a player sees them: waiting, then one comes round the wall for the puck
            var d = new Course { Name = "Defenders" };
            d.Items.AddRange(new[] { new Item("start", -12f, 0f), new Item("finish", 30f, 0f), new Item("wall", 0f, 1.5f), new Item("wall", 0f, -1.5f),
                new Item("man", 2.5f, 0f) { Ai = Minds.Chase }, new Item("man", 7f, 5f) { Ai = Minds.Patrol }, new Item("man", 7f, -5f) });
            if (!run.BeginCourse(d, out var why)) { Log("WRONG: " + why); yield break; }
            yield return Wait(1.5f);
            var f = CourseRules.MakeFrame();
            (Vector3, Vector3) Cam() => (f.P(-9f, -15f) + Vector3.up * 8f, f.P(0f, 0f));
            yield return Shot("11-defenders-wait", Cam(), noHud: true);
            for (float t = 0; t < 6f && run.State != RunState.Running; t += Time.fixedDeltaTime) { yield return new WaitForFixedUpdate(); var v = bot.PlayerBody.transform.forward * 2f; v.y = bot.PlayerBody.Rigidbody.linearVelocity.y; bot.PlayerBody.Rigidbody.linearVelocity = v; }
            for (int n = 1; n <= 4; n++)
            {
                yield return Wait(0.7f);
                yield return Shot($"11-defenders-{n}", Cam(), noHud: true);
                Log($"defenders {n}: {run.State} {run.LastReason}");
            }
            run.Stop();
        }

        // Check both raw game bindings and the text event delivered by a single key press.
        IEnumerator TypingChecks()
        {
            Controls.Greeted = true;
            var kb = UnityEngine.InputSystem.Keyboard.current ?? UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            var chat = Game.The<UIChat>();
            IEnumerator KeyPress(Key key, char letter)
            {
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState(key));
                yield return null;
                // Batch mode has no OS text events. Dispatch to whichever element kept focus after the game action.
                using (var e = KeyDownEvent.GetPooled(letter, KeyCode.None, EventModifiers.None))
                    Builder.Root.panel.visualTree.SendEvent(e);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                yield return null;
                yield return null;
            }
            void Check(bool ok, string what) => Log($"{(ok ? "ok" : "WRONG")}: {what}");
            var c = Samples.Warmup();
            Courses.Mine.Add(new MyCourse { Course = c });
            // The batch server has no local skater, so expose the same HUD as in Practice.
            var mapView = Game.The<UIMinimap>().View;
            var map = mapView.Q("Minimap");
            var display = mapView.style.display;
            mapView.style.display = DisplayStyle.Flex;
            Builder.Open(c);
            yield return new WaitForSecondsRealtime(0.4f);
            Check(!map.visible, "minimap hidden in the editor");
            Click(Builder.Root.Q<Button>("Builder-details"));
            yield return new WaitForSecondsRealtime(0.3f);
            var name = Builder.Root.Q<TextField>("Param-name");
            name.value = "";
            yield return KeyPress(Key.U, 'u');
            Check(!chat.IsFocused && name.value == "u", $"typed U in name, value={name.value}, chat={chat.IsFocused}");
            if (chat.IsFocused) yield break;
            var tip = Builder.Root.Q<TextField>("Param-tip");
            tip.value = "";
            tip.Focus();
            yield return null;
            yield return KeyPress(Key.Y, 'y');
            Check(!chat.IsFocused && tip.value == "y", $"typed Y in tip, value={tip.value}, chat={chat.IsFocused}");
            Builder.Cancel();
            c.Finished(38.4f);
            Courses.OpenPublish(Builder.Root, c);
            yield return new WaitForSecondsRealtime(0.3f);
            var publish = Builder.Root.Q<TextField>("Publish-name");
            publish.value = "";
            publish.Focus();
            yield return null;
            yield return KeyPress(Key.U, 'u');
            Check(!chat.IsFocused && publish.value == "u", $"typed U in publish name, value={publish.value}, chat={chat.IsFocused}");
            var gold = Builder.Root.Q<TextField>("Publish-gold");
            gold.Focus(); yield return null;
            gold.value = "90";
            publish.Focus(); yield return null;
            Check(c.Gold == 90 && c.Silver == 91 && Builder.Root.Q<TextField>("Publish-silver").value == "91", "typed gold keeps silver slower");
            var silver = Builder.Root.Q<SliderInt>("Publish-silver-slider");
            silver.value = silver.highValue;
            Check(c.Silver == 3600, "publish slider reaches the full hour");
            silver.value = silver.lowValue;
            Check(c.Silver == 91, "silver slider stops one second above gold");
            Builder.Cancel();
            Builder.Close();
            var pack = Samples.Pack();
            Builder.Open(pack);
            yield return new WaitForSecondsRealtime(0.3f);
            var timer = Builder.Root.Q<TextField>("Hint-time");
            timer.Focus(); yield return null;
            timer.SelectAll();
            yield return KeyPress(Key.Digit1, '1');
            yield return KeyPress(Key.Digit3, '3');
            Check(timer.value == "13" && timer.panel != null && Builder.FormOpen, "number keys stay in the timer");
            Builder.Root.Focus(); yield return null;
            Check(pack.Shots[0].Time == 13 && !Builder.FormOpen, "timer commits when focus leaves");
            yield return new WaitForSecondsRealtime(0.1f);
            timer = Builder.Root.Q<TextField>("Hint-time");
            timer.Focus(); yield return null;
            timer.value = "8";
            Builder.Cancel(); yield return null;
            Check(pack.Shots[0].Time == 13 && timer.value == "13" && !Builder.FormOpen, "Esc discards a typed timer");
            timer.Focus(); yield return null;
            timer.value = "21";
            Builder.Root.Focus(); yield return null;
            Check(pack.Shots[0].Time == 13 && timer.value == "13", "invalid timer reverts on blur");
            Builder.Close();
            yield return new WaitForSecondsRealtime(0.3f);
            Check(map.visible && map.worldBound.width > 0, "minimap restored after leaving the editor");
            mapView.style.display = display;
            yield return KeyPress(Key.U, 'u');
            Check(chat.IsFocused, "U opens chat after leaving the editor");
        }

        IEnumerator DrillShots(Runner run)
        {
            Controls.Greeted = true;
            IEnumerator Wait(float s) { for (float t = 0; t < s; t += Time.unscaledDeltaTime) yield return null; }
            IEnumerator Press(string id) { yield return null; yield return null; Click(Builder.Root.Q<Button>(id)); yield return Wait(0.2f); }
            void Is(bool ok, string what) => Log($"{(ok ? "ok" : "WRONG")}: {what}");
            void Enter(string id, string v) => Builder.Root.Q<TextField>("Param-" + id).value = v;
            var arena = Rel(run, Rink.Center, -10f, 0f, 1.8f, 16f);
            for (float t = 0; t < 4f && !View.Courses; t += Time.unscaledDeltaTime) yield return null;
            Courses.Mine.Add(new MyCourse { Course = Samples.Pack() });
            Menu.Tab = MenuTab.Courses; Courses.TestList("mine"); Menu.Open();
            yield return Wait(0.5f);
            yield return Shot("mine", arena);
            Click(Menu.Root.Q<Button>("Courses-create-drill"));
            yield return Wait(0.5f);
            var c = Builder.Course;
            Is(c?.IsDrill == true && c.Why != null, "new drill starts as a draft");
            Is(StackedShelf(), "drill shelf stacks tabs above pieces with even buttons and gaps");
            yield return Shot("start", arena, through: Stage.Cam);
            yield return Press("Hint-hands");
            yield return Press("Hint-tune");
            Enter("reps", "0"); Enter("time", "18");
            yield return Press("Param-Apply");
            Is(c.Stage.Time == 20 && Builder.Root.Q("Param-error").resolvedStyle.display == DisplayStyle.Flex, "bad reps leave the stage untouched");
            Enter("reps", "2"); Enter("cue", "Move the puck across your body.");
            yield return Shot("rules", arena, through: Stage.Cam);
            yield return Press("Param-Apply");
            Is(c.Stage.Reps == 2 && c.Stage.Time == 18 && c.Stage.Dribbles == 4, "custom stage settings");
            yield return Press("Shot-add");
            Is(c.Why != null, "incomplete later stage blocks Test all");
            yield return Press("Hint-remove");
            Is(c.Shots.Count == 1 && c.Stage.Reps == 2 && c.Why == null, "remove empty stage without changing the first one");
            yield return Press("Shot-add");
            yield return Press("Hint-cross");
            yield return Press("Hint-mirror");
            Is(c.Shots.Count == 3 && c.Stage.Puck.Z == -6, "mirrored reception");
            yield return Press("Hint-earlier");
            Is(c.StageIndex == 1 && c.Stage.Puck.Z == -6, "stage moved earlier");
            yield return Press("Builder-undo");
            Is(c.StageIndex == 2 && c.Stage.Puck.Z == -6, "undo stage move");
            yield return Press("Shot-add");
            yield return Press("Hint-mine");
            yield return Shot("import", arena, through: Stage.Cam);
            yield return Press("Import-3");
            Is(c.Shots.Count == 4 && c.End?.K == "goal" && c.Stage.Time == 6 && c.Stage.Puck?.Z == 0, "copied first saved shot as a stage");
            yield return Press("Shot-add"); yield return Press("Hint-give");
            Is(c.Stage.Items.Any(i => i.K == "mate"), "give and go stage");
            yield return Press("Shelf-tab-shot");
            yield return null;
            Is(StackedShelf(), "drill Shot row fills the dock with even buttons and gaps");
            yield return Shot("drill", arena, through: Stage.Cam);
            yield return Press("Hint-play");
            yield return Wait(0.7f);
            var body = bot.PlayerBody.transform;
            yield return Shot("ready", (body.position - body.forward * 6f + Vector3.up * 3.2f, body.position + body.forward * 8f));
            Is(View.IsTest && View.Drills.Drill?.Course?.Shots.Count == 1, "test only the selected stage");
            // Drive the actual runner through this stage without simulating a whole human skater.
            for (float t = 0; t < 4 && run.State != RunState.Running; t += Time.unscaledDeltaTime) yield return null;
            var frame = CourseRules.MakeFrame();
            IEnumerator MovePuck(Vector3 at)
            {
                var b = run.CurrentPuck.Rigidbody;
                b.position = b.transform.position = at + Vector3.up * 0.05f;
                b.linearVelocity = Vector3.zero;
                yield return null; yield return null;
            }
            Runner.TestStickTouching = true;
            yield return MovePuck(run.Layout.Gates[0].Ideal);
            yield return MovePuck(frame.P(-1, 27));
            yield return MovePuck(frame.P(-1, 31));
            yield return MovePuck(frame.P(0, CourseRules.GoalX + 0.3f));
            Runner.TestStickTouching = false;
            Is(run.State == RunState.Result && run.LastSuccess, "give and go, gate and goal cleared in order");
            yield return Wait(1.9f);
            Is(Builder.IsOpen && !c.Proven && c.StageIndex == 4, "single-stage clear returns without proof");
            if (!Builder.IsOpen) { Builder.Return(); yield return Wait(0.4f); }
            yield return Press("Builder-test");
            yield return Wait(0.8f);
            Is(View.IsTest && View.Drills.Drill?.Course?.Shots.Count == 5 && View.Drills.Layout?.Dribbles == 4, "Test all starts from stage one");
            yield return Shot("first", (body.position - body.forward * 6f + Vector3.up * 3.2f, body.position + body.forward * 8f));
            Modes.Stop();
        }

        IEnumerator CourseShots(Runner run)
        {
            Controls.Greeted = true;
            for (float t = 0; t < 4f && !View.Courses; t += Time.unscaledDeltaTime) yield return null;
            IEnumerator Wait(float s) { for (float t = 0; t < s; t += Time.unscaledDeltaTime) yield return null; }
            (Vector3, Vector3) none = (Rink.Center + Vector3.up * 8f, Rink.Center + Vector3.forward);
            var arena = Rel(run, Rink.Center, -10f, 0f, 1.8f, 16f);

            // an empty course: what "Create" gives you
            Menu.Tab = MenuTab.Courses; Courses.TestList("mine"); Menu.Open();
            yield return Wait(0.5f);
            yield return Shot("1-mine-empty", arena);
            Click(Menu.Root.Q<Button>("Courses-create"));
            yield return Wait(0.6f);
            Log($"builder open {Builder.IsOpen}, course {Builder.Course?.Name}");
            yield return Shot("2-builder-new", none, through: Stage.Cam);

            // place with the mouse: pick the start on the shelf, click the ice, then a defender and a wall
            IEnumerator Place(string tab, string id, float x, float z)
            {
                int had = Builder.Course.Items.Count;
                Click(Builder.Root.Q<Button>("Shelf-tab-" + tab)); yield return null;
                Click(Builder.Root.Q<Button>("Shelf-" + id)); yield return Wait(0.2f);
                var at = Builder.ScreenOf(x, 0f, z);
                Mouse(EventType.MouseMove, at); yield return Wait(0.1f);
                Mouse(EventType.MouseDown, at); yield return null; Mouse(EventType.MouseUp, at); yield return null;
                Log($"placed {id}: {had} -> {Builder.Course.Items.Count}, at {Builder.Course.Items.LastOrDefault()?.X:0.0} {Builder.Course.Items.LastOrDefault()?.Z:0.0} (aimed {x} {z})");
            }
            yield return Place("route", "start", -30f, 0f);
            yield return Place("cones", "man", -20f, 2f);
            yield return Place("walls", "wall", -8f, 0f);
            yield return Shot("3-builder-placing", none, through: Stage.Cam);
            Builder.Cancel();
            Builder.Close();

            // the sample: whole course, close up, a piece picked
            var c = Samples.Warmup();
            c.Items.Add(new Item("man", -20f, -13f)); c.Items.Add(new Item("man", 33f, 4f, 90));
            Courses.Mine.Add(new MyCourse { Course = c });
            Builder.Open(c, "walls");
            yield return Wait(1f);
            yield return Shot("4-builder-course", none, through: Stage.Cam);
            Builder.TestLook(-2.1f, 0.5f, 26f, new Vector3(-26f, 0.5f, -9f));
            Builder.TestPick(c.Items.Last(i => i.K == "man" && i.X < 0f));
            yield return Wait(0.3f);
            yield return Shot("5-builder-close", none, through: Stage.Cam);

            // test it: skated by steering the real body along the drawn line
            Click(Builder.Root.Q<Button>("Builder-test"));
            yield return Wait(1.5f);
            Log($"testing: builder open {Builder.IsOpen}, state {run.State}, drill {run.Drill?.Name}, test {View.Testing != null}");
            yield return Shot("6-ice-start", PlayerView(run, 2f, 1.9f), true);
            Transform body = bot.PlayerBody.transform;
            yield return Shot("7-ice-3p", (body.position - body.forward * 5f + Vector3.up * 3.2f + body.right * 1.5f, body.position + body.forward * 8f), noHud: false);
            yield return Skate(run, c, 60f);
            yield return Wait(0.3f);
            yield return Shot("8-ice-finish", PlayerView(run, 2f, 1.9f), true);
            yield return Wait(2f);
            Log($"after the finish: state {run.State}, course time {c.Time}, gold {c.Gold}, silver {c.Silver}, builder open {Builder.IsOpen}");

            if (!Builder.IsOpen) { c.Finished(38.4f); Builder.Open(c, "route"); }
            yield return Wait(0.8f);
            Click(Builder.Root.Q<Button>("Builder-publish"));
            yield return Wait(0.5f);
            yield return Shot("9-publish", none, through: Stage.Cam);
            Courses.ClosePublish();
            Builder.Close();

            // a shot pack: the builder, a shot on the ice, its result
            var pack = Samples.Pack();
            Courses.Mine.Add(new MyCourse { Course = pack });
            Builder.Open(pack, "shot");
            yield return Wait(1f);
            yield return Shot("12-pack-builder", none, through: Stage.Cam);
            Click(Builder.Root.Q<Button>("Shot-2"));
            yield return Wait(0.6f);
            yield return Shot("13-pack-shot2", none, through: Stage.Cam);
            Click(Builder.Root.Q<Button>("Builder-test"));
            yield return Wait(1.5f);
            var sh = Shooter.Instance;
            Log($"testing the pack: builder open {Builder.IsOpen}, shot {sh.PackShot} {sh.State}, client {View.Shooting.PackShot} {View.Shooting.State}");
            body = bot.PlayerBody.transform;
            yield return Shot("14-pack-ice", (body.position - body.forward * 5f + Vector3.up * 3.2f + body.right * 1.5f, body.position + body.forward * 8f), noHud: false);
            // every modelled piece side by side, under the arena's own light
            var row = new GameObject("row").transform; row.position = new Vector3(0f, Rink.IceY, 0f);
            int at = 0;
            foreach (var (k, x, z, r) in new[] { ("wallw", 2f, -5f, 0), ("wall", 2f, 0f, 0), ("slot", 2f, 3.6f, 0), ("curve", 1f, 7.5f, 0), ("low", -2.5f, -6f, 30), ("gate", -2f, -1.5f, 0), ("finish", -2f, 4.5f, 0) })
                { Pieces.Build(new Item(k, x, z, r), row); at++; }
            Log($"{at} pieces: {string.Join(", ", row.GetComponentsInChildren<MeshFilter>().Select(m => $"{m.transform.parent.name} {m.sharedMesh.triangles.Length / 3} tris in {m.sharedMesh.subMeshCount}"))}");
            yield return Shot("15-pieces", (new Vector3(2f, Rink.IceY + 2.6f, -11f), new Vector3(0.5f, Rink.IceY + 0.6f, 0f)), noHud: true);
            yield return Shot("15-pieces-back", (new Vector3(-4f, Rink.IceY + 2f, 9f), new Vector3(0.5f, Rink.IceY + 0.8f, 0f)), noHud: true);
            yield return Shot("15-pieces-close", (new Vector3(1.8f, Rink.IceY + 1.5f, -1.6f), new Vector3(3.4f, Rink.IceY + 0.7f, 2f)), noHud: true);
            Object.Destroy(row.gameObject);
            for (float t = 0; t < 4f && sh.State != RunState.Running; t += Time.unscaledDeltaTime) yield return null;
            Runner.TestStickTouching = true;   // this capture scripts the finish, SelfTest checks real stick contact
            if (sh.CurrentPuck) { sh.CurrentPuck.Rigidbody.position = sh.Net.Mouth - sh.Net.Out * 4f + Vector3.up * 0.05f; sh.CurrentPuck.Rigidbody.linearVelocity = sh.Net.Out * 22f; }
            yield return Wait(0.2f);
            for (float t = 0; t < 4f && sh.State == RunState.Running; t += Time.unscaledDeltaTime) yield return null;
            yield return Wait(0.4f);
            Runner.TestStickTouching = false;
            Log($"shot over: goal {sh.LastGoal} '{sh.LastReason}', done {string.Join(",", pack.Shots.Select(s => s.Done))}, builder's {string.Join(",", Builder.Course.Shots.Select(s => s.Done))}");
            yield return Shot("16-pack-result", (body.position - body.forward * 5f + Vector3.up * 3.2f, body.position + body.forward * 8f), noHud: false);
            Modes.Stop(); yield return Wait(0.6f);
            Builder.Close();

            // the Courses tab with made-up Workshop entries (this copy of the game only)
            Course Named(string name, float time, params string[] drop)
            {
                var s = Samples.Warmup(); s.Name = name; s.Tip = ""; s.Items.RemoveAll(i => drop.Contains(i.K)); s.Finished(time); return s;
            }
            Courses.TestFill("popular", new List<FoundCourse>
            {
                new FoundCourse { Id = 1, Owner = 0, Likes = 41, Course = Samples.Warmup() },
                new FoundCourse { Id = 2, Owner = 0, Likes = 12, Course = Samples.Pack() },
                new FoundCourse { Id = 3, Owner = 0, Likes = 3, Course = Named("Test entry 3", 22f, "wallw", "slot", "loopr") }
            });
            Menu.Tab = MenuTab.Courses; Menu.Open();
            yield return Wait(0.8f);
            yield return Shot("10-popular", arena);
            Courses.TestList("mine"); Menu.SetTab(MenuTab.Courses);
            yield return Wait(0.8f);
            yield return Shot("11-mine", arena);
            Menu.Close();
        }

        /// <summary>Takes the puck along the course line and the body a little behind it, both by speed only: gaps and walls are
        /// the game's. The body jumps a puck gap, the puck slides under.</summary>
        IEnumerator Skate(Runner run, Course c, float limit, float speed = 7f)
        {
            var root = Pieces.Root("PC_Line", CourseRules.MakeFrame());
            Vector3 World(Vector3 p) => root.TransformPoint(Pieces.Local(p.x, p.y, p.z));
            var line = CourseRules.Route(c.Items).Points;
            line.Add(line[line.Count - 1] + (line[line.Count - 1] - line[line.Count - 2]).normalized * 1.5f);   // on into the net
            List<Vector3> puckLine = line.Select(World).ToList(), bodyLine = puckLine;
            // where the line hops over something the puck slides under
            var hops = c.Items.Where(i => i.Kind.Hop).Select(i => World(new Vector3(i.X, 0f, i.Z))).ToList();
            Destroy(root.gameObject);
            Rigidbody body = bot.PlayerBody.Rigidbody, puck = run.CurrentPuck.Rigidbody;
            int a = 0, b = 0, gates = 0; float stuck = 0f, top = 0f, jumped = -1f;
            for (float t = 0; t < limit && (run.State == RunState.Ready || run.State == RunState.Running); t += Time.fixedDeltaTime)
            {
                yield return new WaitForFixedUpdate();
                if (!puck) break;
                while (a < puckLine.Count - 1 && Pack.Flat(puckLine[a] - puck.position).magnitude < 0.45f) { a++; stuck = 0f; }
                while (b < Mathf.Min(a, bodyLine.Count - 1) && Pack.Flat(bodyLine[b] - body.position).magnitude < 0.9f) { b++; stuck = 0f; }
                Vector3 go = Pack.Flat(bodyLine[b] - body.position), on = Pack.Flat(puckLine[a] - puck.position);
                float gap = Pack.Flat(puck.position - body.position).magnitude;
                if (b < a && go.magnitude > 0.1f) { go = go.normalized * speed * (gap > 4f ? 1.4f : 1f); body.linearVelocity = new Vector3(go.x, body.linearVelocity.y, go.z); body.MoveRotation(Quaternion.LookRotation(go)); }
                if (run.State == RunState.Running) { on = on.normalized * speed * (gap > 3f ? 0.5f : 1f); puck.linearVelocity = new Vector3(on.x, puck.linearVelocity.y, on.z); }
                else if (t < 1f) { go = bot.PlayerBody.transform.forward * 2f; body.linearVelocity = new Vector3(go.x, body.linearVelocity.y, go.z); }
                bool hop = hops.Any(h => Mathf.Abs(Pack.Flat(h - body.position).magnitude - 2.2f) < 0.3f && Vector3.Dot(h - body.position, go) > 0f);
                if (hop) { if (t > jumped + 1f) { Log($"jump at {body.position}"); bot.PlayerBody.Jump(); jumped = t; } }
                top = Mathf.Max(top, body.position.y - Rink.IceY);
                if (run.GatesPassed != gates) { gates = run.GatesPassed; Log($"gate {gates}/{run.Layout.Gates.Count}: puck {puck.position}, body {body.position}, {run.Elapsed:0.0}s"); }
                if ((stuck += Time.fixedDeltaTime) > 3f) { Log($"STUCK: puck {puck.position} wants {puckLine[a]} ({a}), body {body.position} wants {bodyLine[b]} ({b})"); break; }
            }
            Log($"skated to point {a}/{line.Count}, highest {top:0.0} m, state {run.State} ok {run.LastSuccess} '{run.LastReason}', gates {run.GatesPassed}/{run.Layout?.Gates.Count}, cones {run.ConesHit}, time {run.Elapsed:0.0}");
        }
    }
}
