// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckControl
{
    /// <summary>One of your own courses.</summary>
    internal sealed class MyCourse
    {
        public Course Course;
        /// <summary>Its Workshop item (0 = never published) and what's up there now.</summary>
        public ulong Id;
        public string Published;
        public bool UpToDate => Id != 0 && Published == Course.ToCode();
        public string State => UpToDate ? "Published" : Course.Proven ? "Ready to publish" : "Draft";
    }

    /// <summary>The Courses tab, your own courses on disk, share codes and the publish screen.</summary>
    internal static class Courses
    {
        // ---------- on disk ----------

        sealed class Saved { public string Code; public ulong Id; public string Published; }
        sealed class SavedFile { public List<Saved> Mine = new List<Saved>(); public List<ulong> Liked = new List<ulong>(); }

        static string FilePath => Path.GetFullPath("PuckControl_courses.json");
        public static readonly List<MyCourse> Mine = new List<MyCourse>();
        static readonly HashSet<ulong> liked = new HashSet<ulong>();
        static string written;

        public static void Load()
        {
            Mine.Clear(); liked.Clear(); written = null;
            if (!File.Exists(FilePath)) return;
            SavedFile f = null;
            try { f = JsonConvert.DeserializeObject<SavedFile>(written = File.ReadAllText(FilePath)); }
            catch (Exception e) { Debug.LogWarning("[PuckControl] courses file: " + e.Message); }
            bool lost = f?.Mine == null;
            foreach (var s in f?.Mine ?? new List<Saved>())
            {
                var c = Course.FromCode(s.Code);
                if (c == null) { lost = true; continue; }
                Mine.Add(new MyCourse { Course = c, Id = s.Id, Published = s.Published });
            }
            foreach (var id in f?.Liked ?? new List<ulong>()) liked.Add(id);
            // the next save would wipe what couldn't be read (a newer version's pieces, a broken file): keep a copy
            if (lost) try { File.Copy(FilePath, FilePath + ".bak", true); } catch (IOException) { }
        }

        public static void Save()
        {
            string text = JsonConvert.SerializeObject(new SavedFile
            {
                Mine = Mine.ConvertAll(m => new Saved { Code = m.Course.ToCode(), Id = m.Id, Published = m.Published }),
                Liked = liked.ToList()
            }, Formatting.Indented);
            if (text == written) return;
            try
            {
                File.WriteAllText(FilePath + ".new", text);
                if (File.Exists(FilePath)) File.Replace(FilePath + ".new", FilePath, null); else File.Move(FilePath + ".new", FilePath);
                written = text;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogWarning("[PuckControl] Couldn't save your courses: " + e.Message); }
        }

        // ---------- share codes ----------

        const string Digits = "0123456789ABCDEFGHJKMNPQRSTVWXYZ", Short = "PUCK-";

        /// <summary>A Workshop item's number, short enough to read out.</summary>
        public static string ShortCode(ulong id)
        {
            string s = "";
            for (; id > 0; id /= 32) s = Digits[(int)(id % 32)] + s;
            return Short + s;
        }

        /// <summary>0 = not a share code. Also takes a Workshop link.</summary>
        public static ulong ReadShort(string s)
        {
            s = (s ?? "").Trim();
            int at = s.IndexOf("?id=", StringComparison.Ordinal);
            if (at >= 0) return ulong.TryParse(new string(s.Substring(at + 4).TakeWhile(char.IsDigit).ToArray()), out var link) ? link : 0;
            if (!s.StartsWith(Short, StringComparison.OrdinalIgnoreCase) || s.Length > Short.Length + 12 || s.Length == Short.Length) return 0;
            ulong id = 0;
            foreach (char c in s.Substring(Short.Length).ToUpperInvariant())
            {
                int d = Digits.IndexOf(c == 'O' ? '0' : c == 'I' || c == 'L' ? '1' : c);
                if (d < 0) return 0;
                id = id * 32 + (ulong)d;
            }
            return id;
        }

        static void CopyCode(Course c, ulong id)
        {
            GUIUtility.systemCopyBuffer = id != 0 ? ShortCode(id) : c.ToCode();
            Menu.Status(id != 0 ? "Copied the share code " + ShortCode(id) : "Copied the whole course as text");
        }

        static void Paste()
        {
            string text = GUIUtility.systemCopyBuffer ?? "";
            if (Course.FromCode(text) is Course c)
            {
                c.Time = 0f;   // you haven't finished it yet
                c.Shots?.ForEach(s => s.Done = false);
                if (c.Name.Length == 0) c.Name = NewName(c.IsPack, c.IsDrill);
                Mine.Insert(0, new MyCourse { Course = c });
                Save();
                list = "mine"; shown = 0;
                Menu.SetTab(MenuTab.Courses);
                Menu.Status("Added to your courses");
                return;
            }
            ulong id = ReadShort(text);
            if (id == 0) { Menu.Status("Nothing to paste. Copy a share code first.", bad: true); return; }
            Menu.Status("Looking it up...");
            CourseWorkshop.Find(id, (f, error) =>
            {
                if (f == null) { Menu.Status(error, bad: true); return; }
                pasted = f; list = "popular"; shown = 0;
                if (Menu.IsOpen) Menu.SetTab(MenuTab.Courses);
            });
        }

        // ---------- the tab ----------

        static string list = "popular";
        static int shown;
        static readonly Dictionary<string, List<FoundCourse>> found = new Dictionary<string, List<FoundCourse>>();
        static readonly Dictionary<string, string> trouble = new Dictionary<string, string>();
        static readonly HashSet<string> asking = new HashSet<string>();
        static readonly Dictionary<string, float> asked = new Dictionary<string, float>();
        static FoundCourse pasted;
        static VisualElement rowsBox, preview;
        static readonly List<(VisualElement row, Action<bool> paint)> rows = new List<(VisualElement, Action<bool>)>();
        static bool sure;

        /// <summary>For the headless checks: put these in a list instead of asking Steam.</summary>
        internal static void TestFill(string which, List<FoundCourse> l) { found[which] = l; asked[which] = float.MaxValue; list = which; shown = 0; }
        internal static void TestList(string which) { list = which; shown = 0; }

        public static void ShowMine(Course c)
        {
            list = "mine";
            shown = Mathf.Max(0, Mine.FindIndex(m => m.Course == c));
        }

        static IEnumerable<FoundCourse> Found()
        {
            if (pasted != null && list == "popular") yield return pasted;
            if (found.TryGetValue(list, out var l)) foreach (var f in l) if (pasted == null || f.Id != pasted.Id || list != "popular") yield return f;
        }

        static void Ask(string which)
        {
            if (asking.Contains(which) || asked.TryGetValue(which, out var at) && Time.unscaledTime - at < 120f) return;
            asking.Add(which);
            CourseWorkshop.List(which == "new", 1, (l, error) =>
            {
                asking.Remove(which);
                trouble[which] = error;
                if (error == null) { found[which] = l; asked[which] = Time.unscaledTime; }
                if (Menu.IsOpen && Menu.Tab == MenuTab.Courses && list == which && rowsBox?.panel != null) FillRows();
            });
        }

        public static string Hint => View.CanTrain(out var why) ? "COURSE EDITOR BETA  ·  CLICK TO PREVIEW  ·  ESC CLOSES" : why.ToUpperInvariant();

        public static void BuildTab(VisualElement body)
        {
            var split = Menu.Row0();
            split.style.alignItems = Align.FlexStart;
            body.Add(split);

            var left = new VisualElement { pickingMode = PickingMode.Ignore };
            left.style.width = Menu.ListW; left.style.height = Menu.BodyH;
            split.Add(left);
            var seg = Menu.Row0();
            seg.style.marginBottom = 8; seg.style.flexShrink = 0;
            foreach (var t in new[] { "popular", "new", "mine" })
            {
                var b = Menu.SmallButton(t.ToUpperInvariant(), () => { list = t; shown = 0; Menu.SetTab(MenuTab.Courses); Menu.Click(); });
                b.name = "Courses-" + t;
                b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.marginBottom = 0;
                b.style.marginRight = t == "mine" ? 0 : 4;
                b.style.backgroundColor = t == list ? Menu.Ink : Menu.Row;
                b.style.color = t == list ? Menu.Window : Menu.Ink;
                seg.Add(b);
            }
            left.Add(seg);
            var scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            scroll.style.flexGrow = 1; scroll.style.flexShrink = 1;
            rowsBox = scroll.contentContainer;
            left.Add(scroll);
            var drill = Menu.SmallButton("NEW DRILL", () => New(false, true));
            drill.name = "Courses-create-drill";
            var make = Menu.SmallButton("NEW COURSE", () => New(false));
            make.name = "Courses-create";
            var shots = Menu.SmallButton("NEW SHOT PACK", () => New(true));
            shots.name = "Courses-create-pack";
            var paste = Menu.SmallButton("PASTE CODE", Paste);
            foreach (var pair in new[] { new[] { drill, make }, new[] { shots, paste } })
            {
                var buttons = Menu.Row0();
                buttons.style.marginTop = 5; buttons.style.flexShrink = 0;
                foreach (var b in pair)
                {
                    b.style.flexBasis = 0; b.style.flexGrow = 1;
                    b.style.paddingLeft = b.style.paddingRight = 4;
                    b.style.unityTextAlign = TextAnchor.MiddleCenter;
                    b.style.marginBottom = 0; b.style.marginRight = b == pair[0] ? 4 : 0;
                    buttons.Add(b);
                }
                left.Add(buttons);
            }

            preview = new VisualElement { pickingMode = PickingMode.Ignore };
            preview.style.width = Menu.PreviewW; preview.style.marginLeft = Menu.Gap;
            split.Add(preview);
            if (list != "mine") Ask(list);
            FillRows();
        }

        static void FillRows()
        {
            rowsBox.Clear(); rows.Clear();
            string empty = null;
            if (list == "mine")
            {
                for (int i = 0; i < Mine.Count; i++) AddRow(i, Mine[i].Course, Kind(Mine[i].Course) + Mine[i].State, 0);
                if (Mine.Count == 0) empty = "You haven't made a course yet.";
            }
            else
            {
                int i = 0;
                foreach (var f in Found()) AddRow(i++, f.Course, By(f), f.Likes, f);
                if (i == 0) empty = asking.Contains(list) ? "Loading..." : trouble.TryGetValue(list, out var t) && t != null ? t : "Nobody has shared a course yet.";
            }
            if (empty != null)
            {
                var l = Menu.Text(rowsBox, 20, Menu.Dim);
                l.text = empty; l.style.whiteSpace = WhiteSpace.Normal; l.style.marginTop = 12;
            }
            shown = Mathf.Clamp(shown, 0, Mathf.Max(0, rows.Count - 1));
            ShowCourse(shown);
        }

        static string Kind(Course c) => c.IsDrill ? $"Drill  ·  {c.Shots.Count} stage{(c.Shots.Count == 1 ? "" : "s")}  ·  " : !c.IsPack ? "" : c.Shots.Count == 1 ? "1 shot  ·  " : $"{c.Shots.Count} shots  ·  ";
        static string By(FoundCourse f) => f.By.Length > 0 ? Kind(f.Course) + "by " + f.By : Kind(f.Course).TrimEnd(' ', '·');

        static void AddRow(int i, Course c, string sub, uint likes, FoundCourse f = null)
        {
            var row = Menu.Row0();
            row.name = "Course-" + i;
            row.pickingMode = PickingMode.Position;
            row.style.height = 62; row.style.marginBottom = 6;
            row.style.paddingLeft = 14; row.style.paddingRight = 14;
            var names = new VisualElement { pickingMode = PickingMode.Ignore };
            names.style.flexGrow = 1; names.style.flexShrink = 1; names.style.overflow = Overflow.Hidden;
            var name = Menu.Text(names, 22, Menu.Ink, true);
            name.text = c.Name; name.style.marginBottom = 0; name.style.textOverflow = TextOverflow.Ellipsis; name.style.overflow = Overflow.Hidden;
            var by = Menu.Text(names, 16, Menu.Dim);
            by.text = sub; by.style.marginBottom = 0;
            // Steam sends names a moment after the list
            if (f != null && f.By.Length == 0) by.schedule.Execute(() => by.text = By(f)).Every(500).Until(() => f.By.Length > 0);
            row.Add(names);
            VisualElement heart = null; Label count = null;
            if (likes > 0)
            {
                heart = Hud.Icon("b_like", 18, Menu.Dim);
                heart.style.marginRight = 6; heart.style.marginLeft = 10;
                row.Add(heart);
                count = Menu.Text(row, 18, Menu.Dim, true);
                count.text = likes.ToString(); count.style.marginBottom = 0;
            }
            var medal = Store.Get(c.Key).Medal;
            if (medal != Medal.None)
            {
                var chip = new VisualElement { pickingMode = PickingMode.Ignore };
                chip.style.width = 14; chip.style.height = 14; chip.style.marginLeft = 12; chip.style.flexShrink = 0;
                chip.style.backgroundColor = Hud.MedalColor(medal);
                row.Add(chip);
            }
            void Paint(bool on)
            {
                row.style.backgroundColor = on ? Menu.Ink : Menu.Row;
                name.style.color = on ? Menu.Window : Menu.Ink;
                by.style.color = on ? Menu.Window : Menu.Dim;
                if (heart != null) { heart.style.unityBackgroundImageTintColor = on ? Menu.Window : Menu.Dim; count.style.color = on ? Menu.Window : Menu.Dim; }
            }
            Paint(false);
            row.RegisterCallback<ClickEvent>(ev => { ev.StopPropagation(); Menu.Click(); ShowCourse(i); });
            rowsBox.Add(row);
            rows.Add((row, Paint));
        }

        static void ShowCourse(int i)
        {
            if (shown < rows.Count) rows[shown].paint(false);
            shown = i; sure = false;
            preview.Clear();
            if (i >= rows.Count) return;
            rows[i].paint(true);
            var mine = list == "mine" ? Mine[i] : null;
            var f = mine == null ? Found().ElementAt(i) : null;
            var c = mine?.Course ?? f.Course;
            ulong id = mine == null ? f.Id : mine.UpToDate ? mine.Id : 0;

            var img = new VisualElement { pickingMode = PickingMode.Ignore };
            img.style.width = Menu.PreviewW; img.style.height = Menu.PreviewH - 20;
            img.style.backgroundColor = Menu.Row;
            img.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            if (Picture(c) is Texture2D t) img.style.backgroundImage = new StyleBackground(t);
            preview.Add(img);
            var title = Menu.Text(preview, 34, Menu.Ink, true);
            title.text = c.Name.ToUpperInvariant(); title.style.marginTop = 8;
            var tip = Menu.Text(preview, 18, Menu.Dim);
            tip.text = c.Tip.Length > 0 ? c.Tip : mine != null && c.Why != null ? c.Why : "";
            tip.style.whiteSpace = WhiteSpace.Normal; tip.style.height = 46;

            var foot = Menu.Row0();
            foot.style.marginTop = 8;
            var rec = Store.Get(c.Key);
            if (rec.Medal != Medal.None)
            {
                var chip = new VisualElement { pickingMode = PickingMode.Ignore };
                chip.style.width = 16; chip.style.height = 16; chip.style.marginRight = 10; chip.style.flexShrink = 0;
                chip.style.backgroundColor = Hud.MedalColor(rec.Medal);
                foot.Add(chip);
            }
            var best = Menu.Text(foot, 22, rec.Best > 0 ? Menu.Ink : Menu.Dim, true);
            if (c.IsPack) best.text = rec.Clears > 0 ? $"BEST {rec.Best:0}/{c.Shots.Count}" : $"GOLD AT {Shots.Need(Medal.Gold, c.Shots.Count)}/{c.Shots.Count}";
            else best.text = rec.Best > 0 ? $"BEST {rec.Best:0.0}S" : c.Gold > 0 ? $"GOLD UNDER {c.Gold}S" : "";
            best.style.marginBottom = 0; best.style.flexGrow = 1;

            Button Small(string text, Action act)
            {
                var b = Menu.SmallButton(text, act);
                b.name = "Course-" + text.ToLowerInvariant().Replace(' ', '-');
                b.style.height = 52; b.style.marginBottom = 0;
                foot.Add(b);
                return b;
            }
            if (f != null)
            {
                bool did = liked.Contains(f.Id);
                var b = Small(did ? "LIKED" : "LIKE", () => Like(f));
                if (did) b.SetEnabled(false);
            }
            if (mine != null)
            {
                Button del = null;
                del = Small("DELETE", () =>
                {
                    if (!sure) { sure = true; del.text = "SURE?"; return; }
                    Mine.Remove(mine); Save(); FillRows();
                    Menu.Status(mine.Id != 0 ? "Deleted here. It's still on the Workshop." : "Deleted");
                });
                Small("EDIT", () => Builder.Open(c));
            }
            Small("CODE", () => { CopyCode(c, id); Menu.Click(); });
            if (mine != null && mine.State == "Ready to publish") Small("PUBLISH", () => { if (Builder.Open(c)) OpenPublish(Builder.Root, c); });

            bool finished = mine == null || c.Proven;
            var go = new Button(() =>
            {
                if (!finished) { Builder.TestFromMenu(c); return; }
                if (View.StartCourse(c, null, out var why)) Menu.Close(); else Menu.Status(why, bad: true);
            }) { name = "Course-start", text = finished ? "START" : c.IsDrill ? "TEST ALL" : "FINISH IT" };
            go.AddToClassList("button");
            go.style.width = 180; go.style.height = 52; go.style.flexShrink = 0;
            go.style.fontSize = 26; go.style.unityFontStyleAndWeight = FontStyle.Bold;
            go.style.backgroundColor = Menu.Ink; go.style.color = Menu.Window;
            go.style.marginLeft = 0; go.style.marginRight = 0;
            go.style.unityTextAlign = TextAnchor.MiddleCenter; go.style.paddingLeft = 0; go.style.paddingRight = 0;
            Menu.NoBorder(go);
            go.SetEnabled(c.Why == null);
            foot.Add(go);
            preview.Add(foot);
        }

        static void Like(FoundCourse f)
        {
            if (Store.Get(f.Course.Key).Clears <= 0) { Menu.Status(f.Course.IsPack ? "Play the pack once to like it" : "Finish the course once to like it"); return; }
            CourseWorkshop.Like(f.Id, error =>
            {
                if (error != null) { Menu.Status(error, bad: true); return; }
                liked.Add(f.Id); f.Likes++;
                Save();
                if (Menu.IsOpen && Menu.Tab == MenuTab.Courses) FillRows();
            });
        }

        static string NewName(bool pack, bool drill = false)
        {
            string name = drill ? "My drill " : pack ? "My shot pack " : "My course ";
            int n = 1;
            while (Mine.Any(m => m.Course.Name == name + n)) n++;
            return name + n;
        }

        static void New(bool pack, bool drill = false)
        {
            var c = drill ? Course.NewDrill(NewName(false, true)) : pack ? Course.NewPack(NewName(true)) : new Course { Name = NewName(false) };
            if (!Builder.Open(c, pack ? "shot" : "route", "start")) return;
            Mine.Insert(0, new MyCourse { Course = c });
            Save();
        }

        // ---------- pictures ----------

        static readonly Dictionary<string, Texture2D> pictures = new Dictionary<string, Texture2D>();

        static Texture2D Picture(Course c)
        {
            if (pictures.TryGetValue(c.Key, out var t) && t) return t;
            if (pictures.Count > 60) Dispose();
            return pictures[c.Key] = Stage.Shoot(c, 1116, 600);
        }

        public static void Dispose()
        {
            foreach (var p in pictures.Values) if (p) UnityEngine.Object.Destroy(p);
            pictures.Clear();
        }

        // ---------- publish ----------

        static VisualElement sheet;
        /// <summary>The publish screen is up: the keyboard is for its text boxes.</summary>
        public static bool Publishing => sheet?.parent != null;
        public static void ClosePublish() { sheet?.RemoveFromHierarchy(); sheet = null; }

        public static void OpenPublish(VisualElement over, Course c)
        {
            ClosePublish();
            var mine = Mine.Find(m => m.Course == c);
            if (mine == null || !c.Proven) return;
            var veil = new VisualElement { name = "Publish", pickingMode = PickingMode.Position };
            veil.style.position = Position.Absolute;
            veil.style.left = 0; veil.style.right = 0; veil.style.top = 0; veil.style.bottom = 0;
            veil.style.alignItems = Align.Center; veil.style.justifyContent = Justify.Center;
            veil.style.backgroundColor = new Color(0f, 0f, 0f, 0.5f);
            sheet = veil;
            over.Add(veil);
            Menu.GameWindow("PUBLISH", 1232, out var content, veil, ClosePublish);

            var split = Menu.Row0();
            split.style.alignItems = Align.FlexStart;
            content.Add(split);
            var form = new VisualElement { pickingMode = PickingMode.Ignore };
            form.style.width = 500; form.style.marginRight = 20;
            split.Add(form);
            var img = new VisualElement { pickingMode = PickingMode.Ignore };
            img.style.width = 680; img.style.height = 366;
            img.style.backgroundColor = Menu.Row;
            img.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            var picture = Picture(c);
            if (picture) img.style.backgroundImage = new StyleBackground(picture);
            split.Add(img);

            Field(form, "Name", c.Name, Course.MaxName, v => c.Name = Course.Clean(v, Course.MaxName));
            Field(form, "Tip", c.Tip, Course.MaxTip, v => c.Tip = Course.Clean(v, Course.MaxTip));

            VisualElement MedalRow(string text, Medal m)
            {
                var r = Menu.Row0();
                r.style.height = 46; r.style.marginTop = 4;
                var chip = new VisualElement { pickingMode = PickingMode.Ignore };
                chip.style.width = 16; chip.style.height = 16; chip.style.marginRight = 12;
                chip.style.backgroundColor = Hud.MedalColor(m);
                r.Add(chip);
                var l = Menu.Text(r, 22, Menu.Ink, true);
                l.text = text; l.style.marginBottom = 0; l.style.minWidth = 148;
                form.Add(r);
                return r;
            }
            if (c.IsPack)
            {
                int n = c.Shots.Count;
                foreach (var m in new[] { Medal.Gold, Medal.Silver, Medal.Bronze })
                    MedalRow($"{m}: {Shots.Need(m, n)} of {n} goals", m);
            }
            else
            {
                var silver = new NumberControl("Publish-silver", "s", c.Silver, c.Gold + 1, 3600, 0, v => c.Silver = (int)v);
                var gold = new NumberControl("Publish-gold", "s", c.Gold, Mathf.CeilToInt(c.Time), 3000, 0, v =>
                {
                    c.Gold = (int)v;
                    c.Silver = Mathf.Max(c.Silver, c.Gold + 1);
                    silver.SetMinimum(c.Gold + 1);
                });
                MedalRow("Gold under", Medal.Gold).Add(gold);
                MedalRow("Silver under", Medal.Silver).Add(silver);
                MedalRow("Bronze for any finish", Medal.Bronze);
                var own = Menu.Text(form, 18, Menu.Dim);
                own.text = $"You finished in {c.Time:0.0}s. Gold can't be faster than that.";
                own.style.whiteSpace = WhiteSpace.Normal; own.style.marginTop = 6;
            }

            var terms = Menu.Text(content, 16, Menu.Dim);
            terms.text = "Goes on Puck's Steam Workshop under your Steam name. By submitting this item, you agree to the workshop terms of service.";
            terms.style.whiteSpace = WhiteSpace.Normal; terms.style.marginTop = 14;
            var foot = Menu.Row0();
            foot.style.marginTop = 8;
            var read = Menu.SmallButton("TERMS", CourseWorkshop.OpenAgreement);
            read.style.marginBottom = 0;
            foot.Add(read);
            var status = Menu.Text(foot, 20, Menu.Bad, true);
            status.style.flexGrow = 1; status.style.flexShrink = 1; status.style.marginBottom = 0; status.style.marginLeft = 12; status.style.whiteSpace = WhiteSpace.Normal;
            Button go = null;
            go = Menu.SmallButton(mine.Id != 0 ? "UPDATE" : "PUBLISH", () =>
            {
                if (c.Name.Length == 0) { status.text = "Give it a name first"; return; }
                status.text = ""; go.text = "PUBLISHING..."; go.SetEnabled(false);
                Save();
                string sent = c.ToCode();
                CourseWorkshop.Publish(c, mine.Id, picture, (id, error) =>
                {
                    mine.Id = id;   // kept even after a failure, so trying again updates that item instead of making another
                    if (error == null) mine.Published = sent;
                    Save();
                    if (sheet != veil) return;
                    if (error != null) { status.text = error; go.text = "TRY AGAIN"; go.SetEnabled(true); return; }
                    asked.Clear();
                    ClosePublish();
                    Builder.Say("Published. Share code " + ShortCode(id) + " copied", true);
                    GUIUtility.systemCopyBuffer = ShortCode(id);
                });
            });
            go.name = "Publish-go";
            go.style.width = 220; go.style.height = 52; go.style.fontSize = 26; go.style.marginBottom = 0; go.style.marginRight = 0;
            go.style.backgroundColor = Menu.Ink; go.style.color = Menu.Window; go.style.unityTextAlign = TextAnchor.MiddleCenter;
            foot.Add(go);
            content.Add(foot);
        }

        static void Field(VisualElement parent, string label, string value, int max, Action<string> set)
        {
            var l = Menu.Text(parent, 18, Menu.Dim);
            l.text = label; l.style.marginBottom = 2;
            var t = new TextField { value = value, maxLength = max, name = "Publish-" + label.ToLowerInvariant() };
            t.style.height = 46; t.style.marginBottom = 8; t.style.marginLeft = 0; t.style.marginRight = 0;
            t.RegisterValueChangedCallback(e => set(e.newValue));
            parent.Add(t);
            if (t.Q("unity-text-input") is VisualElement box)
            {
                box.style.backgroundColor = Menu.Input; box.style.color = Menu.Ink;
                box.style.fontSize = 20; box.style.paddingLeft = 10; box.style.paddingRight = 10;
                box.style.unityTextAlign = TextAnchor.MiddleLeft;
                Menu.NoBorder(box);
                box.style.overflow = Overflow.Hidden;
            }
        }
    }
}
