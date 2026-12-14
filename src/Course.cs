// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UnityEngine;

namespace PuckControl
{
    /// <summary>One kind of piece in the course builder. Metres; a piece faces +x (the way you skate), +z is the
    /// skater's right.</summary>
    internal sealed class Kind
    {
        public string Id, Name;
        /// <summary>Footprint: along the way you skate, and across it.</summary>
        public float L, W;
        /// <summary>Degrees per turn, and the spacing of the snap grid.</summary>
        public int Turn = 90;
        public float Grid = 0.5f;
        /// <summary>Counts in the route order (gates and loops). Loop: +1 = left, -1 = right.</summary>
        public bool Step;
        public int Loop;
        /// <summary>Only one per course: "start" or "end".</summary>
        public string One;
        /// <summary>Always sits at a real net.</summary>
        public bool AtNet;
        /// <summary>You jump over it (the route line hops).</summary>
        public bool Hop;
        /// <summary>Free-standing training equipment that defenders must skate around.</summary>
        public bool Gear;
        /// <summary>A ready-made group: placing it places these pieces.</summary>
        public Item[] Parts;
        /// <summary>Dragging lays a row of them, this far apart.</summary>
        public float Row;
        public bool Straight => Ends != null && Row > 0f;
        /// <summary>Where walls join up: the two ends of a piece, and the way out of it there.</summary>
        public (Vector2 at, Vector2 way)[] Ends;
    }

    internal sealed class Item
    {
        public string K;
        public float X, Z;
        /// <summary>The puck of a shot: how fast it's already moving, m/s, the way it points (0 = it lies still).</summary>
        public float V;
        public float ReturnSpeed => V == 0 ? 12f : V;
        /// <summary>A defender: what they do (see Minds).</summary>
        public int Ai;
        // Zero keeps the original geometry or behavior and the original share code.
        public float Length, Pace, Range;
        public float Width => Length > 0f ? Length : Kind.W;
        public float Stretch => Length > 0f ? Length / Kind.W : 1f;
        public float Speed => Pace > 0f ? Pace : Minds.Speed(Ai);
        public float Reach => Range > 0f ? Range : Minds.Range(Ai);
        public int R;
        public Item() { }
        public Item(string k, float x, float z, int r = 0, float v = 0f) { K = k; X = x; Z = z; R = r; V = v; }
        public Kind Kind => Kinds.Get(K);
        public Item Copy() => (Item)MemberwiseClone();
        public void Set(Item o) { X = o.X; Z = o.Z; V = o.V; Ai = o.Ai; R = o.R; Length = o.Length; Pace = o.Pace; Range = o.Range; }
    }

    internal static class Kinds
    {
        static readonly Dictionary<string, Kind> all = new Dictionary<string, Kind>();
        public static Kind Get(string id) => id != null && all.TryGetValue(id, out var k) ? k : null;
        public static IEnumerable<Kind> All => all.Values;

        internal sealed class Tab { public string Id, Name; public Kind[] Kinds; }
        public static readonly Tab[] Tabs, ShotTabs, DrillTabs;

        static void Add(string id, string name, float l, float w, Action<Kind> more = null)
        {
            var k = new Kind { Id = id, Name = name, L = l, W = w };
            more?.Invoke(k);
            all[id] = k;
        }

        static void Set(string id, string name, IEnumerable<Item> parts) =>
            all[id] = new Kind { Id = id, Name = name, Grid = 1.5f, Parts = parts.ToArray() };

        static IEnumerable<Item> Row(int n, float gap, Func<int, float> z) =>
            Enumerable.Range(0, n).Select(i => new Item("cone", (i - (n - 1) / 2f) * gap, z(i)));

        static Kinds()
        {
            Add("start", "Start", 2.4f, 2.4f, k => { k.One = "start"; k.Turn = 15; });
            Add("gate", "Gate", 0.6f, 4.5f, k => { k.Step = true; k.Turn = 15; });
            Add("gatew", "Wide gate", 0.6f, 8f, k => { k.Step = true; k.Turn = 15; });
            Add("loopl", "Loop left", 4.2f, 4.2f, k => { k.Step = true; k.Loop = 1; k.Turn = 15; });
            Add("loopr", "Loop right", 4.2f, 4.2f, k => { k.Step = true; k.Loop = -1; k.Turn = 15; });
            Add("finish", "Finish line", 1.4f, 5f, k => { k.One = "end"; k.Turn = 15; });
            Add("goal", "Goal", 1.7f, 3.8f, k => { k.One = "end"; k.AtNet = true; });
            Add("puck", "Puck", 0.6f, 0.6f, k => { k.One = "puck"; k.Turn = 5; k.Grid = 0.25f; });

            Add("mate", "Give & go", 4.6f, 2.2f, k => { k.Step = true; k.Turn = 15; k.Grid = 0.25f; });
            // A passer places the normal shot puck with a velocity, never a second puck.
            Set("passer", "Passer", new[] { new Item("puck", 0f, 0f, 0, 10f) });
            Get("passer").Grid = 0.25f; Get("passer").Turn = 5;

            Add("cone", "Cone", 0.8f, 0.8f, k => { k.Turn = 15; k.Row = 3f; });
            Set("cones", "Cone row", Row(5, 3f, i => 0f));
            Set("conez", "Zigzag", Row(6, 2.5f, i => i % 2 == 1 ? 1.5f : -1.5f));
            Set("conec", "Cone curve", Enumerable.Range(0, 6).Select(i =>
            {
                float a = (i / 5f - 0.5f) * 1.9f;
                return new Item("cone", 5f * Mathf.Sin(a), 5f * (1f - Mathf.Cos(a)) - 1f);
            }));
            Add("man", "Defender", 1f, 1.2f, k => k.Turn = 15);

            void Straight(Kind k)
            {
                k.Turn = 45; k.Grid = 0.75f; k.Row = k.W;
                k.Ends = new[] { (new Vector2(0f, -k.W / 2f), Vector2.down), (new Vector2(0f, k.W / 2f), Vector2.up) };
            }
            Add("wall", "Wall", 0.3f, 3f, Straight);
            Add("wallw", "Long wall", 0.3f, 6f, Straight);
            Add("curve", "Curved wall", 3f, 3f, k =>
            {
                k.Grid = 1.5f;
                k.Ends = new[] { (new Vector2(CourseRules.CurveR - 1.5f, 1.5f), Vector2.up), (new Vector2(-1.5f, 1.5f - CourseRules.CurveR), Vector2.left) };
            });
            Add("low", "Hurdle", 0.3f, 3f, k => { k.Hop = true; Straight(k); });
            Add("slot", "Puck gap", 0.5f, 3f, k => { k.Hop = true; Straight(k); });

            void Gear(Kind k) { k.Gear = true; k.Turn = 15; k.Grid = 0.25f; }
            Add("tire", "Tire", 1.3f, 1.3f, k => { Gear(k); k.Row = 4f; });
            Add("deke", "Deke bar", 0.46f, 2.4f, Gear);
            Add("rebound", "Rebounder", 0.40f, 2.8f, Gear);
            Set("tires", "Tire weave", Enumerable.Range(0, 4).Select(n =>
                new Item("tire", n * 4f - 6f, n % 2 == 0 ? -1.25f : 1.25f)));
            Set("bars", "Deke line", new[] { new Item("deke", -2.6f, 0, 60), new Item("deke", 0, 0, 120), new Item("deke", 2.6f, 0, 60) });
            Set("triangle", "Triangle", new[] { new Item("deke", -1, 0), new Item("deke", 0.5f, 0.866f, 60), new Item("deke", 0.5f, -0.866f, 300) });

            foreach (var id in new[] { "tires", "bars", "triangle" }) { Get(id).Turn = 15; Get(id).Grid = 0.25f; }

            Set("snake", "Snake", Enumerable.Range(0, 4).SelectMany(i => new[]
                { new Item("cone", i * 5f - 7.5f, 0f), new Item("gate", i * 5f - 7.5f, i % 2 == 1 ? 2.6f : -2.6f) }));
            Set("eight", "Figure 8", new[] { new Item("loopl", 0f, -4.5f), new Item("loopr", 0f, 4.5f) });
            Set("chicane", "Chicane", new[] { new Item("wallw", -4.5f, -3f), new Item("wallw", 0f, 3f), new Item("wallw", 4.5f, -3f) });

            var gear = T("gear", "Gear", "tire deke rebound tires bars triangle");
            Tabs = new[]
            {
                T("route", "Route", "start gate gatew loopl loopr finish goal"),
                T("cones", "Cones", "cone cones conez conec man"),
                T("walls", "Walls", "wall wallw curve low slot"),
                gear,
                T("sets", "Sets", "snake eight chicane"),
            };
            DrillTabs = new[]
            {
                T("route", "Route", "start gate gatew loopl loopr finish"),
                T("shot", "Shot", "puck passer mate goal"),
                Tabs[1], Tabs[2], gear, Tabs[4]
            };
            ShotTabs = new[]
            {
                T("shot", "Shot", "start puck passer"),
                T("cones", "Cones", "man cone cones conez conec"),
                T("walls", "Walls", "wall wallw curve low slot"),
                gear,
            };
        }

        static Tab T(string id, string name, string kinds) => new Tab { Id = id, Name = name, Kinds = kinds.Split(' ').Select(Get).ToArray() };
    }

    /// <summary>One shot of a pack or stage of a custom drill: where you stand, where the puck is and where it's going, what's in the way.</summary>
    internal sealed class PackShot
    {
        public const int MinTime = 2, MaxTime = 20;
        public List<Item> Items = new List<Item>();
        /// <summary>Seconds you get, from when you move.</summary>
        public int Time = 6;
        // Drill stages share the same placement, pass and mirror tools as shots.
        public const int MaxCue = 60, MaxReps = 4, MaxDribbles = 20, MaxStageTime = 60;
        public int Reps = 1, Dribbles, ConeLimit = -1;
        public string Cue = "";
        public static PackShot Stage() => new PackShot { Time = 30 };
        public string StageWhy => Start == null ? "Place a start" : !Items.Any(i => i.Kind.One == "end") ? "Place a finish or goal" : null;
        public string Objective
        {
            get
            {
                var actions = new List<string>();
                if (Puck?.V > 0) actions.Add("Receive");
                if (Items.Any(i => i.Kind.Step)) actions.Add(Items.Any(i => i.K == "mate") ? "Give & go" : "Follow the route");
                if (Dribbles > 0) actions.Add($"{Dribbles} dribble{(Dribbles == 1 ? "" : "s")}");
                actions.Add(Items.Any(i => i.K == "goal") ? "Score" : "Cross the line");
                return string.Join("  ·  ", actions);
            }
        }
        /// <summary>You scored it since you last changed it.</summary>
        public bool Done;
        public Item Start => Items.Find(i => i.K == "start");
        public Item Puck => Items.Find(i => i.K == "puck");
        public string Why => Start == null ? "Place a start" : Puck == null ? "Place a puck" : null;
        // As in the built-in pass drills, aim just ahead of the skater, clear of their skates.
        public Vector2 Blade => CourseRules.ToWorld(Start, 1.2f, 0f);

        public int PassAngle(Item p)
        {
            Vector2 d = Blade - new Vector2(p.X, p.Z);
            return (Mathf.RoundToInt(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg) + 360) % 360;
        }

        public void AimPass()
        {
            var p = Puck;
            p.R = PassAngle(p);
            if (p.V == 0f) p.V = 10f;
        }

        public PackShot Mirrored()
        {
            var copy = Copy();
            copy.Done = false;
            foreach (var i in copy.Items)
            {
                i.Z = -i.Z;
                if (i.K == "loopl") i.K = "loopr";
                else if (i.K == "loopr") i.K = "loopl";
                // A quarter turn puts the curved wall's inside corner on the reflected side.
                i.R = ((i.K == "curve" ? 450 : 360) - i.R) % 360;
            }
            return copy;
        }

        public PackShot Copy() => new PackShot { Items = Course.CopyItems(Items), Time = Time, Done = Done, Reps = Reps, Dribbles = Dribbles, ConeLimit = ConeLimit, Cue = Cue };
    }

    /// <summary>A course: pieces on the ice in course coordinates (metres from centre ice; see CourseRules.MakeFrame).
    /// The order of the gates and loops in Items is the order you skate them. With Shots it's a shot pack instead: shots on
    /// one net, played in order, and Items is the one being looked at.</summary>
    internal sealed class Course
    {
        public const int MaxItems = 250, MaxShots = 20, MaxStages = 12, MaxName = 32, MaxTip = 120;
        /// <summary>Steam keeps 5000 bytes of metadata with a Workshop item: the whole course has to fit in there.</summary>
        public const int MaxCode = 4900;
        const string Prefix = "PUCK1-";

        public string Name = "", Tip = "";
        /// <summary>Medal times, and the maker's own finish (0 = not finished since the last edit).</summary>
        public int Gold, Silver;
        public float Time;
        public List<Item> Items = new List<Item>();
        public List<PackShot> Shots;

        public bool IsDrill { get; private set; }
        public bool Multi => Shots != null;
        public bool IsPack => Multi && !IsDrill;
        public int Capacity => IsDrill ? MaxStages : MaxShots;
        public int StageIndex { get; private set; }
        public PackShot Stage => IsDrill ? Shots[StageIndex] : null;
        public static Course NewDrill(string name) => new Course
        {
            Name = name, IsDrill = true, Shots = new List<PackShot> { PackShot.Stage() }
        }.At(0);
        /// <summary>Every piece it has, in all its shots.</summary>
        public int Count => Multi ? Shots.Sum(s => s.Items.Count) : Items.Count;
        /// <summary>You finished it, or scored every shot in it: it can be done, so it can be shared.</summary>
        public bool Proven => Why == null && (IsPack ? Shots.All(s => s.Done) : Time > 0f);
        /// <summary>This course with one of its shots to look at.</summary>
        public Course At(int shot)
        {
            if (Multi)
            {
                StageIndex = Mathf.Clamp(shot, 0, Shots.Count - 1);
                Items = Shots[StageIndex].Items;
            }
            return this;
        }
        public static Course NewPack(string name)
        {
            var c = new Course { Name = name, Shots = new List<PackShot> { new PackShot() } };
            return c.At(0);
        }

        public string Why => Multi ? PackWhy : !Items.Any(i => i.K == "start") ? "Place a start" : !Items.Any(i => i.Kind.One == "end") ? "Place a finish" : null;
        string PackWhy
        {
            get
            {
                int n = Shots.FindIndex(s => (IsDrill ? s.StageWhy : s.Why) != null);
                if (IsDrill && n >= 0) return Shots.Count == 1 ? Shots[n].StageWhy : $"Stage {n + 1} · {Shots[n].StageWhy}";
                return n < 0 ? null : Shots.Count == 1 ? Shots[n].Why : $"Shot {n + 1}: {Shots[n].Why.ToLowerInvariant()}";
            }
        }
        // Skip unfinished drafts while testing a pack. A scored round still needs all its shots.
        public int NextPlayable(int from, bool unscored = false)
        {
            for (int n = 1; n < Shots.Count; n++)
            {
                int i = (from + n) % Shots.Count;
                if (Shots[i].Why == null && (!unscored || !Shots[i].Done)) return i;
            }
            return from;
        }

        public Item Start => Items.Find(i => i.K == "start");
        public Item End => Items.Find(i => i.Kind.One == "end");
        public Course Copy() => new Course { Name = Name, Tip = Tip, Gold = Gold, Silver = Silver, Time = Time, IsDrill = IsDrill, Items = Multi ? null : CopyItems(Items), Shots = Shots?.ConvertAll(s => s.Copy()) }.At(0);
        public static List<Item> CopyItems(List<Item> l) => l.ConvertAll(i => i.Copy());

        /// <summary>Records and ghosts go by the layout itself, so the same course keeps your best time however you got
        /// it, and an edited one starts fresh.</summary>
        public string Key
        {
            get
            {
                ulong h = 14695981039346656037;
                foreach (char c in LayoutText(false)) { h ^= c; h *= 1099511628211; }
                return "course-" + h.ToString("x16");
            }
        }

        public void Finished(float time)
        {
            Time = Mathf.Max(0.1f, Mathf.Round(time * 10f) / 10f);
            if (Gold <= 0) { Gold = Mathf.CeilToInt(Time * 1.15f); Silver = Mathf.CeilToInt(Time * 1.6f); }
            // Long drills can have 48 one-minute reps. Keep both targets readable by FromCode.
            Gold = Mathf.Clamp(Gold, Mathf.CeilToInt(Time), 3000);
            Silver = Mathf.Clamp(Silver, Gold + 1, 3600);
        }

        // ---------- text form: what goes over the network, into files, share codes and Workshop metadata ----------

        static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        string LayoutText(bool done)
        {
            var sb = new StringBuilder();
            void Add(List<Item> items)
            {
                foreach (var i in items)
                {
                    sb.Append(i.K).Append(' ').Append(F(i.X)).Append(' ').Append(F(i.Z)).Append(' ').Append(i.R);
                    if (i.V != 0f) sb.Append(' ').Append(F(i.V));
                    if (i.Ai != 0) sb.Append(' ').Append(i.Ai);
                    if (i.Pace != 0f || i.Range != 0f) sb.Append(' ').Append(F(i.Speed)).Append(' ').Append(F(i.Reach));
                    if (i.Length != 0f) sb.Append(' ').Append(F(i.Length));
                    sb.Append('\n');
                }
            }
            if (!Multi) Add(Items);
            else foreach (var s in Shots)
            {
                if (IsDrill)
                {
                    sb.Append($"@ {s.Time} {s.Reps} {s.Dribbles} {s.ConeLimit}");
                    if (done && s.Cue.Length != 0) sb.Append(' ').Append(Clean(s.Cue, PackShot.MaxCue));
                }
                else
                {
                    sb.Append("# ").Append(s.Time);
                    if (done && s.Done) sb.Append(" 1");
                }
                sb.Append('\n');
                Add(s.Items);
            }
            return sb.ToString();
        }

        public string ToCode()
        {
            string text = $"{Clean(Name, MaxName)}\n{Clean(Tip, MaxTip)}\n{Gold} {Silver} {F(Time)}\n{LayoutText(true)}";
            using var ms = new MemoryStream();
            using (var z = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
            {
                var raw = Encoding.UTF8.GetBytes(text);
                z.Write(raw, 0, raw.Length);
            }
            return Prefix + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>Reads a code from anywhere (clipboard, Workshop, another player). Anything that isn't a course this
        /// version understands gives null: unknown pieces, pieces outside the boards, more than it should hold.</summary>
        public static Course FromCode(string code)
        {
            try
            {
                code = code?.Trim();
                if (code == null || !code.StartsWith(Prefix) || code.Length > MaxCode * 2) return null;
                string b = code.Substring(Prefix.Length).Replace('-', '+').Replace('_', '/');
                var packed = Convert.FromBase64String(b.PadRight((b.Length + 3) / 4 * 4, '='));
                var raw = new byte[40000];   // far more than MaxItems needs; a longer one is not a course
                int n = 0;
                using (var z = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
                    for (int got; (got = z.Read(raw, n, raw.Length - n)) > 0;) { n += got; if (n == raw.Length) return null; }
                return Parse(Encoding.UTF8.GetString(raw, 0, n));
            }
            catch (Exception e) when (e is FormatException || e is InvalidDataException || e is IOException || e is ArgumentException) { return null; }
        }

        static Course Parse(string text)
        {
            var lines = text.Split('\n');
            if (lines.Length < 3) return null;
            var c = new Course { Name = Clean(lines[0], MaxName), Tip = Clean(lines[1], MaxTip) };
            var t = lines[2].Split(' ');
            if (t.Length != 3 || !int.TryParse(t[0], out c.Gold) || !int.TryParse(t[1], out c.Silver) || !Num(t[2], 0f, 3600f, out c.Time)) return null;
            if (c.Gold < 0 || c.Silver < 0 || c.Gold > 3600 || c.Silver > 3600) return null;
            for (int i = 3; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                var p = lines[i].Split(' ');
                if (p[0] == "@")
                {
                    if (c.IsPack || !c.Multi && c.Items.Count != 0) return null;
                    c.IsDrill = true;
                    c.Shots ??= new List<PackShot>();
                    var stage = PackShot.Stage();
                    p = lines[i].Split(new[] { ' ' }, 6);
                    if (p.Length < 5 || c.Shots.Count >= MaxStages ||
                        !int.TryParse(p[1], out stage.Time) || stage.Time < PackShot.MinTime || stage.Time > PackShot.MaxStageTime ||
                        !int.TryParse(p[2], out stage.Reps) || stage.Reps < 1 || stage.Reps > PackShot.MaxReps ||
                        !int.TryParse(p[3], out stage.Dribbles) || stage.Dribbles < 0 || stage.Dribbles > PackShot.MaxDribbles ||
                        !int.TryParse(p[4], out stage.ConeLimit) || stage.ConeLimit < -1 || stage.ConeLimit > MaxItems) return null;
                    if (p.Length == 6) stage.Cue = Clean(p[5], PackShot.MaxCue);
                    c.Shots.Add(stage);
                    c.Items = stage.Items;
                    continue;
                }
                if (p[0] == "#")   // the next shot
                {
                    if (c.IsDrill) return null;
                    if (c.Shots == null) { if (c.Items.Count > 0) return null; c.Shots = new List<PackShot>(); }
                    var shot = new PackShot { Done = p.Length == 3 && p[2] == "1" };
                    if (p.Length < 2 || p.Length > 3 || c.Shots.Count >= MaxShots || !int.TryParse(p[1], out shot.Time) || shot.Time < PackShot.MinTime || shot.Time > PackShot.MaxTime) return null;
                    c.Shots.Add(shot);
                    c.Items = shot.Items;
                    continue;
                }
                if (p.Length != 4 && p.Length != 5 && p.Length != 7) return null;
                var it = new Item { K = p[0] };
                var k = it.Kind;
                if (k == null || k.Parts != null || c.Count >= MaxItems) return null;
                if (it.K == "mate" && !c.IsDrill) return null;
                if (c.IsPack ? k.Step || k.One == "end" : !c.IsDrill && k.One == "puck") return null;
                if (!Num(p[1], -50f, 50f, out it.X) || !Num(p[2], -50f, 50f, out it.Z) || !int.TryParse(p[3], out it.R)) return null;
                if (p.Length > 4)
                {
                    if (it.K == "man")
                    {
                        if (!int.TryParse(p[4], out it.Ai) || it.Ai < 0 || it.Ai >= Minds.Names.Length) return null;
                        if (p.Length == 7)
                        {
                            if (it.Ai == Minds.Stand || !Num(p[5], Minds.MinSpeed, Minds.MaxSpeed, out it.Pace) ||
                                !Num(p[6], Minds.MinRange, Minds.MaxRange, out it.Range)) return null;
                        }
                    }
                    else if (p.Length != 5) return null;
                    else if (it.K is "puck" or "mate") { if (!Num(p[4], it.K == "mate" ? 2f : 0f, CourseRules.MaxSpeed, out it.V)) return null; }
                    else if (!k.Straight || !Num(p[4], CourseRules.MinWall, CourseRules.MaxWall, out it.Length)) return null;
                }
                it.R = ((it.R % 360) + 360) % 360;
                if (k.AtNet) CourseRules.SnapToNet(it);
                if (!CourseRules.Fits(it) || k.One != null && c.Items.Any(o => o.Kind.One == k.One)) return null;
                c.Items.Add(it);
            }
            return c.At(0);
        }

        static bool Num(string s, float min, float max, out float v) =>
            float.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v) && v >= min && v <= max;

        /// <summary>One line of plain text: labels read tags, so a course name can't carry any.</summary>
        public static string Clean(string s, int max)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "") if (c != '<' && c != '>' && !char.IsControl(c) && sb.Length < max) sb.Append(c);
            return sb.ToString().Trim();
        }

        // ---------- what the runner judges ----------

        /// <summary>The drill the runner plays for this course.</summary>
        public Drill ToDrill() => new Drill
        {
            Id = Key, Name = Name, Tip = string.IsNullOrEmpty(Stage?.Cue) ? Tip : Stage.Cue, Objective = Stage?.Objective ?? Tip, Gold = Gold, Silver = Silver, Course = this,
            Build = ToLayout
        };

        public Layout ToLayout(Frame f)
        {
            Vector3 At(Item i) => f.P(i.Z, i.X);
            Vector3 Dir(float deg) => CourseRules.Way(f, deg);
            var s = Start;
            var l = new Layout { Start = At(s), Facing = Dir(s.R), FinishInNet = End.K == "goal", Dribbles = Stage?.Dribbles ?? 0 };
            Vector3 from = l.Start;
            int step = 0;
            foreach (var i in Items)
            {
                var k = i.Kind;
                if (i.K == "cone" || k.Loop != 0) l.Cones.Add(At(i));
                if (!k.Step) continue;
                if (i.K == "mate")
                {
                    var target = At(i) + Dir(i.R) * CourseRules.BladeOffset;
                    l.Gates.Add(Step(new Gate(target, target) { ReturnSpeed = i.ReturnSpeed }, step));
                }
                else if (k.Loop != 0)
                {
                    // Radiating from the cone, one every 45 degrees from a quarter turn after you arrive to just short of a
                    // full one (the drawn line only just closes the circle): the only way through them in order is around it.
                    Vector3 d = Pack.Flat(from - At(i));
                    float a0 = Mathf.Atan2(Vector3.Dot(d, f.R), Vector3.Dot(d, f.F)) * Mathf.Rad2Deg;
                    for (int n = 2; n <= 7; n++)
                    {
                        Vector3 dir = Dir(a0 - k.Loop * 45f * n);
                        l.Gates.Add(Step(new Gate(At(i) + dir * 0.45f, At(i) + dir * 6f, At(i) + dir * 2.4f), step));
                    }
                }
                else l.Gates.Add(Step(new Gate(At(i) - Dir(i.R + 90f) * (k.W / 2f), At(i) + Dir(i.R + 90f) * (k.W / 2f)), step));
                from = At(i);
                step++;
            }
            l.Steps = step;
            if (!l.FinishInNet)
                l.Gates.Add(Step(new Gate(At(End) - Dir(End.R + 90f) * 2.5f, At(End) + Dir(End.R + 90f) * 2.5f), step));
            l.PathLength = CourseRules.Route(Items)?.Length ?? 1f;
            return l;
        }

        static Gate Step(Gate g, int step) { g.Step = step; return g; }

        /// <summary>The shooting spot a pack is played as.</summary>
        public Shot ToShot() => new Shot { Id = "pack", Name = Name, Objective = "Score.", Tip = Tip, Pack = this };

        /// <summary>Shot `n` of a pack, the way the shooting rounds play one.</summary>
        public ShotSetup ToSetup(int n, Frame f)
        {
            var shot = Shots[n]; Item s = shot.Start, p = shot.Puck;
            var o = new ShotSetup { Start = f.P(s.Z, s.X), Facing = CourseRules.Way(f, s.R), Puck = f.P(p.Z, p.X), PuckVelocity = CourseRules.Way(f, p.R) * p.V, TimeLimit = shot.Time };
            o.Path.Add(o.Puck);
            o.Aim = PuckControl.Shots.FarSide(f.Net, o.Puck);
            return o;
        }
    }

    /// <summary>The line through the start, gates, loops and finish, every 0.2 m, hopping where you'd jump.</summary>
    internal sealed class CourseRoute { public List<Vector3> Points = new List<Vector3>(); public float Length; }

    /// <summary>Geometry of courses: what fits inside the boards, where the line goes.</summary>
    internal static class CourseRules
    {
        // The rink courses are made for: the standard one, measured from the game. Pieces are placed from centre ice.
        public const float BladeOffset = 1.3f, CatchRadius = 0.95f;
        public const float HalfX = 45.75f, HalfZ = 22.5f, Corner = 11.5f, GoalX = 40.235f;
        /// <summary>The fastest a pack's puck can come at you, m/s.</summary>
        public const float MaxSpeed = 40f;
        public const float MinWall = 1f, MaxWall = 9f;

        /// <summary>The middle of a curved wall runs this far round its corner (-1.5, +1.5).</summary>
        public const float CurveR = 2.89f;

        /// <summary>The way a piece turned `deg` looks, on this rink.</summary>
        public static Vector3 Way(Frame f, float deg) => f.F * Mathf.Cos(deg * Mathf.Deg2Rad) + f.R * Mathf.Sin(deg * Mathf.Deg2Rad);

        /// <summary>Courses always point the same way, whichever net the drills use: +x is toward one fixed net.</summary>
        public static Frame MakeFrame()
        {
            if (!Rink.Ensure()) return null;
            var net = Rink.Nets.OrderByDescending(n => n.Out.z + n.Out.x * 0.1f).FirstOrDefault();
            return net == null ? null : new Frame(net);
        }

        /// <summary>The net a course ends at (or the one nearest its finish line).</summary>
        public static NetInfo NetOf(Course c, Frame f)
        {
            float side = c.End != null && c.End.X < 0f ? -1f : 1f;
            return Rink.Nets.OrderByDescending(n => Vector3.Dot(n.Out, f.F) * side).FirstOrDefault();
        }

        public static void SnapToNet(Item i)
        {
            i.R = i.X < 0f ? 180 : 0;
            i.X = i.X < 0f ? -GoalX : GoalX; i.Z = 0f;
        }

        public static Vector2 ToLocal(Item i, float x, float z)
        {
            float a = i.R * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a), dx = x - i.X, dz = z - i.Z;
            return new Vector2(dx * c + dz * s, -dx * s + dz * c);
        }

        public static Vector2 ToWorld(Item i, float lx, float lz)
        {
            float a = i.R * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Vector2(i.X + lx * c - lz * s, i.Z + lx * s + lz * c);
        }

        static readonly Vector2[] CornerSigns = { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };

        public static bool Fits(Item i)
        {
            var k = i.Kind;
            foreach (var c in CornerSigns)
                if (!Inside(ToWorld(i, c.x * k.L / 2f * 0.98f, c.y * i.Width / 2f * 0.98f))) return false;
            return true;
        }

        static bool Inside(Vector2 p)
        {
            float x = Mathf.Abs(p.x), z = Mathf.Abs(p.y);
            if (x > HalfX || z > HalfZ) return false;
            float dx = x - (HalfX - Corner), dz = z - (HalfZ - Corner);
            return dx < 0f || dz < 0f || dx * dx + dz * dz <= Corner * Corner;
        }

        /// <summary>The closest spot at least `gap` off the boards.</summary>
        public static Vector2 Within(Vector2 p, float gap)
        {
            p = new Vector2(Mathf.Clamp(p.x, gap - HalfX, HalfX - gap), Mathf.Clamp(p.y, gap - HalfZ, HalfZ - gap));
            var c = new Vector2(Mathf.Sign(p.x) * (HalfX - Corner), Mathf.Sign(p.y) * (HalfZ - Corner));
            Vector2 d = p - c;
            return d.x * c.x > 0f && d.y * c.y > 0f && d.magnitude > Corner - gap ? c + d.normalized * (Corner - gap) : p;
        }

        public static List<Item> Steps(List<Item> items) => items.FindAll(i => i.Kind.Step);

        // ---------- the line ----------

        const float Sample = 0.2f;

        public static CourseRoute Route(List<Item> items)
        {
            var s = items.Find(i => i.K == "start");
            if (s == null) return null;
            var via = new List<Vector2> { new Vector2(s.X, s.Z), ToWorld(s, 2f, 0f) };
            void Through(Item i)
            {
                Vector2 n = ToWorld(i, 1f, 0f) - new Vector2(i.X, i.Z), at = new Vector2(i.X, i.Z);
                if (Vector2.Dot(at - via[via.Count - 1], n) < 0f) n = -n;
                via.Add(at - n); via.Add(at); via.Add(at + n);
            }
            foreach (var i in Steps(items))
            {
                if (i.K == "mate") { via.Add(ToWorld(i, BladeOffset, 0)); continue; }
                if (i.Kind.Loop == 0) { Through(i); continue; }
                Vector2 l = via[via.Count - 1];
                float d = -i.Kind.Loop, a0 = Mathf.Atan2(l.y - i.Z, l.x - i.X) + d * 0.75f;
                for (int n = 0; n <= 12; n++)
                {
                    float q = a0 + d * n / 12f * 5.6f;
                    via.Add(new Vector2(i.X + 2.1f * Mathf.Cos(q), i.Z + 2.1f * Mathf.Sin(q)));
                }
            }
            var e = items.Find(i => i.Kind.One == "end");
            if (e != null && e.K == "goal")
            {
                float side = Mathf.Sign(e.X);
                via.Add(new Vector2(e.X - side * 3f, e.Z)); via.Add(new Vector2(e.X - side * 0.9f, e.Z));
            }
            else if (e != null) Through(e);

            var r = new CourseRoute();
            var line = Smooth(via, out r.Length);
            foreach (var p in line) r.Points.Add(new Vector3(p.x, 0f, p.y));
            foreach (var h in items.Where(i => i.Kind.Hop))
                for (int n = 0; n < r.Points.Count; n++)
                {
                    Vector3 p = r.Points[n]; var q = ToLocal(h, p.x, p.z);
                    if (Mathf.Abs(q.x) < 2f && Mathf.Abs(q.y) < h.Width / 2f + 0.3f)
                        r.Points[n] = p + Vector3.up * (1.3f * (1f - q.x * q.x / 4f));
                }
            return r;
        }

        /// <summary>Centripetal Catmull-Rom through the points, resampled every Sample metres.</summary>
        static List<Vector2> Smooth(List<Vector2> p, out float length)
        {
            const int Per = 16;
            var fine = new List<Vector2>();
            for (int i = 0; i + 1 < p.Count; i++)
            {
                Vector2 a = p[i], b = p[i + 1];
                Vector2 before = i > 0 ? p[i - 1] : 2f * a - b, after = i + 2 < p.Count ? p[i + 2] : 2f * b - a;
                float t1 = Mathf.Sqrt((b - a).magnitude);
                if (t1 < 1e-3f) continue;
                float t0 = Mathf.Sqrt((a - before).magnitude), t2 = Mathf.Sqrt((after - b).magnitude);
                if (t0 < 1e-3f) t0 = t1;
                if (t2 < 1e-3f) t2 = t1;
                Vector2 m0 = ((a - before) / t0 - (b - before) / (t0 + t1) + (b - a) / t1) * t1;
                Vector2 m1 = ((b - a) / t1 - (after - a) / (t1 + t2) + (after - b) / t2) * t1;
                for (int n = 0; n < Per; n++)
                {
                    float t = n / (float)Per, u = t * t, v = u * t;
                    fine.Add((2f * v - 3f * u + 1f) * a + (v - 2f * u + t) * m0 + (-2f * v + 3f * u) * b + (v - u) * m1);
                }
            }
            fine.Add(p[p.Count - 1]);
            var line = new List<Vector2> { fine[0] };
            length = 0f;
            float next = Sample;
            for (int i = 1; i < fine.Count; i++)
            {
                float d = (fine[i] - fine[i - 1]).magnitude;
                for (; d > 0f && length + d >= next; next += Sample) line.Add(Vector2.Lerp(fine[i - 1], fine[i], (next - length) / d));
                length += d;
            }
            line.Add(fine[fine.Count - 1]);
            return line;
        }
    }

    /// <summary>Courses that come with the mod.</summary>
    internal static class Samples
    {
        static Item G(string k, float x, float z, int r = 0, float v = 0f) => new Item(k, x, z, r, v);

        static IEnumerable<Item> Weave(int n, float x, float z) => Enumerable.Range(0, n).SelectMany(i => new[]
            { G("cone", x + i * 5f, z), G("gate", x + i * 5f, z + (i % 2 == 1 ? 2.6f : -2.6f)) });

        public static Course Warmup()
        {
            var c = new Course { Name = "Round the Houses", Tip = "Snake the cones, spin round the last one, then slip the puck through the gap." };
            c.Items.Add(G("start", -35f, -9f));
            c.Items.AddRange(Weave(5, -27f, -9f));
            c.Items.AddRange(new[]
            {
                G("gate", 8f, -9f), G("loopr", 27f, -4f), G("wallw", 12f, 13.5f, 90), G("wallw", 12f, 7.5f, 90), G("gate", 18f, 12f, 180), G("slot", 12f, 12f), G("slot", 12f, 9f), G("gate", 6f, 12f, 180),
                G("cone", -3f, 10.5f), G("cone", -8f, 10.5f), G("gate", -8f, 13f, 180), G("cone", -13f, 10.5f), G("gate", -13f, 8f, 180), G("goal", -GoalX, 0f, 180)
            });
            return c;
        }

        public static PackShot Hands()
        {
            var s = new PackShot { Time = 20, Dribbles = 4, ConeLimit = 0, Cue = "Keep the puck moving across your body between gates." };
            s.Items.Add(G("start", -14, 0));
            s.Items.AddRange(Weave(3, -8, 0));
            s.Items.Add(G("finish", 8, 0));
            return s;
        }

        public static PackShot GiveAndGo()
        {
            var s = new PackShot { Time = 18, Cue = "Pass into the green circle, then receive and shoot." };
            s.Items.AddRange(new[] { G("start", 17, -3), G("mate", 23, 6, 240),
                G("gate", 29, -1), G("goal", GoalX, 0) });
            return s;
        }

        public static PackShot Receive(bool pressure)
        {
            var s = new PackShot { Time = pressure ? 9 : 14,
                Cue = pressure ? "Protect the puck on the turn and shoot before the chase." : "Cushion the pass, cut inside the tire and shoot." };
            s.Items.AddRange(new[] { G("start", 17, -5), G("puck", 19, 6), G("tire", 23, -4),
                G("gate", 25, -1, 30), G("goal", GoalX, 0) });
            s.AimPass();
            if (pressure) s.Items.Add(new Item("man", 10, -6) { Ai = Minds.Chase, Pace = 4, Range = 18 });
            return s;
        }

        // Same shooting lane, then a cross-slot feed, then pressure from a backchecker.
        public static PackShot Slot(bool pass, bool pressure = false)
        {
            var s = new PackShot { Time = pressure ? 4 : 6 };
            s.Items.Add(G("start", 30f, -4f, 15));
            s.Items.Add(pass ? G("puck", 31.25f, 9f) : G("puck", 31.5f, -3.5f));
            if (pass) s.AimPass();
            if (pressure) s.Items.Add(new Item("man", 22f, -6f, 180) { Ai = Minds.Chase });
            return s;
        }

        /// <summary>One-timers and drives on a defender.</summary>
        public static Course Pack()
        {
            var c = new Course { Name = "Quick Hands", Tip = "Passes from everywhere. Get it on net before the defender matters.", Shots = new List<PackShot>() };
            void Shot(int time, params Item[] items) => c.Shots.Add(new PackShot { Time = time, Items = items.ToList() });
            Shot(6, G("start", 26f, 0f), G("puck", 27.5f, 0f));
            Shot(6, G("start", 28f, -5f), G("puck", 36f, 13f, 245, 9f), G("man", 34f, -1f, 90));
            Shot(6, G("start", 30f, 6f, 345), G("puck", 20f, -8f, 45, 10f));
            Shot(8, G("start", 14f, 0f), G("puck", 15.5f, 0f), G("man", 26f, 0f), G("cone", 26f, -3f), G("cone", 26f, 3f));
            Shot(6, G("start", 37f, 9f, 270), G("puck", 37f, 7.5f, 270), G("low", 34f, 3f));
            return c.At(0);
        }

        const float GoalX = CourseRules.GoalX;
    }
}
