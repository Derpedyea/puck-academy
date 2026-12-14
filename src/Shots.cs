// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PuckControl
{
    /// <summary>One shot: where you stand, which way you face, where the puck is, and a worked example of how to score.</summary>
    internal sealed class ShotSetup
    {
        public Vector3 Start, Facing, Puck;
        /// <summary>Non-zero = a pass: the puck spawns at `Puck` and slides off when you start.</summary>
        public Vector3 PuckVelocity;
        public float TimeLimit = 4f;
        /// <summary>The example (H): the puck's route from where it spawns to where you shoot (first leg is the pass
        /// on pass spots), then the shot to `Aim`, a point just inside the net.</summary>
        public readonly List<Vector3> Path = new List<Vector3>();
        public Vector3 Aim;
        public bool IsPass => PuckVelocity != Vector3.zero;
        // The feeder can be off camera. Call out its side relative to the starting stance.
        public string FeedCue
        {
            get
            {
                if (!IsPass) return "Score with your stick.";
                var from = Pack.Flat(Puck - Start);
                float side = Vector3.Dot(from, Vector3.Cross(Vector3.up, Facing));
                string where = Mathf.Abs(side) > 0.75f ? (side > 0f ? "right" : "left")
                    : Vector3.Dot(from, Facing) < 0f ? "behind" : "ahead";
                return $"Pass from {where}  ·  {Mathf.RoundToInt(PuckVelocity.magnitude * 3.6f)} km/h";
            }
        }
        public Vector3 ShootFrom => Path[Path.Count - 1];
    }

    internal sealed class Shot
    {
        public string Id, Name, Objective, Tip;
        /// <summary>The example as 2 short steps, shown with H next to the ghost puck.</summary>
        public string[] Steps;
        /// <summary>(frame, side of the net +-1, forehand side +-1 relative to the skater's right) -> setup.</summary>
        public Func<Frame, int, int, ShotSetup> Build;
        /// <summary>A shot pack somebody made (see Course.Shots), played like one of ours.</summary>
        public Course Pack;
        public string RecordId => Pack != null ? Pack.Key : "shot_" + Id;
    }

    /// <summary>Shooting mode: rounds of 10 shots from awkward spots, alternating sides of the net.</summary>
    internal static class Shots
    {
        public const int RoundShots = 10;
        /// <summary>Goals for a medal: 3, 5 and 8 out of 10, and the same share of a shot pack. Not measured on players
        /// yet (no bot can shoot like one).</summary>
        public static int Need(Medal m, int of) => Mathf.CeilToInt(of * (m == Medal.Gold ? 8 : m == Medal.Silver ? 5 : 3) / 10f);
        public const string MixedId = "mixed";

        public static Medal MedalFor(int goals, int of)
        {
            foreach (var m in new[] { Medal.Gold, Medal.Silver, Medal.Bronze }) if (goals >= Need(m, of)) return m;
            return Medal.None;
        }

        static Vector3 ToNet(Frame f, Vector3 from) => Pack.Flat(f.Net.Mouth - from).normalized;
        static Vector3 RightOf(Vector3 facing) => Vector3.Cross(Vector3.up, facing);

        /// <summary>Just inside the net on the far side from `from`. From a wide angle, a shot at the middle clips
        /// the near post (measured headless: puck stopped dead on the post 0.4 m before the line).</summary>
        public static Vector3 FarSide(NetInfo net, Vector3 from) =>
            net.Mouth + net.Out * 0.3f - net.Right * (Mathf.Sign(Vector3.Dot(from - net.Mouth, net.Right)) * net.HalfWidth * 0.55f);

        static Vector3 NearSide(NetInfo net, Vector3 from) =>
            net.Mouth + net.Out * 0.3f + net.Right * (Mathf.Sign(Vector3.Dot(from - net.Mouth, net.Right)) * net.HalfWidth * 0.4f);

        static ShotSetup Route(ShotSetup o, NetInfo net, bool far, params Vector3[] via)
        {
            o.Path.Add(o.Puck);
            o.Path.AddRange(via);
            o.Aim = far ? FarSide(net, o.ShootFrom) : NearSide(net, o.ShootFrom);
            return o;
        }

        public static readonly List<Shot> All = new List<Shot>
        {
            new Shot
            {
                Id = "sharp", Name = "Sharp Angle",
                Objective = "Right by the goal line, facing the boards. Score.",
                Tip = "From here the net is a sliver. Open the angle first.",
                Steps = new[] { "Pull the puck toward the middle, away from the boards.", "Shoot for the far post." },
                Build = (f, s, h) =>
                {
                    var o = new ShotSetup { Start = f.P(s * 5.5f, f.Goal - 1.8f), Facing = f.F };
                    o.Puck = o.Start + o.Facing * 1.2f;
                    return Route(o, f.Net, true, f.P(s * 4.2f, f.Goal - 1.6f), f.P(s * 3f, f.Goal - 2.6f));
                }
            },
            new Shot
            {
                Id = "backhand", Name = "Backhand Side",
                Objective = "Puck on your backhand in the slot. Get the shot off fast.",
                Tip = "3.5 s from your first move. No time to settle it.",
                Steps = new[] { "Drag the puck across your body to your forehand.", "Shoot straight away." },
                Build = (f, s, h) =>
                {
                    var o = new ShotSetup { Start = f.P(s * 2f, f.Goal - 7f), TimeLimit = 3.5f };
                    o.Facing = ToNet(f, o.Start);
                    Vector3 r = RightOf(o.Facing);
                    o.Puck = o.Start + o.Facing * 0.8f - r * (h * 0.9f);
                    return Route(o, f.Net, true, o.Start + o.Facing * 1.1f + r * (h * 0.6f));
                }
            },
            new Shot
            {
                Id = "turn", Name = "Back to the Net",
                Objective = "You face away from the net, puck in front. Turn and score.",
                Tip = "Turn the way your blade is: puck on your forehand the whole way round.",
                Steps = new[] { "Turn toward your forehand side, puck staying on the blade.", "Shoot as soon as the net is in front of you." },
                Build = (f, s, h) =>
                {
                    var o = new ShotSetup { Start = f.P(s * 1.5f, f.Goal - 6.5f) };
                    o.Facing = -ToNet(f, o.Start);
                    Vector3 r = RightOf(o.Facing);
                    o.Puck = o.Start + o.Facing * 1f;
                    return Route(o, f.Net, true, o.Start + o.Facing * 0.7f + r * (h * 1.1f), o.Start + r * (h * 1.4f),
                                 o.Start - o.Facing * 0.9f + r * (h * 0.8f));
                }
            },
            new Shot
            {
                Id = "skates", Name = "In Your Skates",
                Objective = "The puck is behind you. Dig it out and score.",
                Tip = "Glide forward a touch so it comes out from under you.",
                Steps = new[] { "Reach back on your forehand side and pull it out.", "Push it out in front and shoot." },
                Build = (f, s, h) =>
                {
                    var o = new ShotSetup { Start = f.P(s * 2.5f, f.Goal - 8f) };
                    o.Facing = ToNet(f, o.Start);
                    Vector3 r = RightOf(o.Facing);
                    o.Puck = o.Start - o.Facing * 0.6f;
                    return Route(o, f.Net, true, o.Start - o.Facing * 0.3f + r * (h * 0.9f), o.Start + o.Facing * 0.9f + r * (h * 0.6f));
                }
            },
            new Shot
            {
                Id = "wrap", Name = "Wraparound",
                Objective = "Start behind the goal line. Come round the post and tuck it in.",
                Tip = "Stay tight to the post. Wide turns give the angle away.",
                Steps = new[] { "Skate out past the goal line, puck tight to the post.", "Tuck it in at the near post." },
                Build = (f, s, h) =>
                {
                    float hw = f.Net.HalfWidth, x = hw + 1.2f;
                    var o = new ShotSetup { Start = f.P(s * x, f.Goal + f.Net.Depth + 0.8f), Facing = -f.F };
                    o.Puck = o.Start + o.Facing * 0.8f;
                    return Route(o, f.Net, false, f.P(s * (hw + 0.6f), f.Goal - 0.3f), f.P(s * (hw - 0.2f), f.Goal - 0.9f));
                }
            },
            new Shot
            {
                Id = "pass", Name = "Pass From Behind",
                Objective = "A pass slides in from behind you when you start. Take it and score.",
                Tip = "Watch it come past. Don't chase it, let it come to the blade.",
                Steps = new[] { "Blade flat on the ice, out in front on your forehand.", "Let the pass hit the blade, then shoot." },
                Build = (f, s, h) =>
                {
                    // From behind you on the forehand side, across your front: an untouched pass runs wide of the net.
                    var o = new ShotSetup { Start = f.P(s * 2.5f, f.Goal - 8f), TimeLimit = 4.5f };
                    o.Facing = ToNet(f, o.Start);
                    Vector3 r = RightOf(o.Facing);
                    Vector3 to = o.Start + o.Facing * 1f + r * (h * 0.5f);
                    o.Puck = o.Start - o.Facing * 4f + r * (h * 5f);
                    o.PuckVelocity = Pack.Flat(to - o.Puck).normalized * 9f;
                    return Route(o, f.Net, true, to);
                }
            },
            new Shot
            {
                Id = "cross", Name = "Cross-Ice Pass",
                Objective = "A pass comes across the slot when you start. Score off it.",
                Tip = "Blade ready before it gets there. Meet it, don't wait.",
                Steps = new[] { "Get your blade out in front, where the pass is going.", "Shoot the moment it arrives: a one-timer." },
                Build = (f, s, h) =>
                {
                    var o = new ShotSetup { Start = f.P(s * 3f, f.Goal - 7f), TimeLimit = 4.5f };
                    o.Facing = ToNet(f, o.Start);
                    Vector3 to = o.Start + o.Facing * 1.2f;
                    o.Puck = f.P(-s * 8f, f.Goal - 6f);
                    o.PuckVelocity = Pack.Flat(to - o.Puck).normalized * 10f;
                    return Route(o, f.Net, true, to);
                }
            },
            new Shot
            {
                Id = "boards", Name = "Off the Boards",
                Objective = "Puck along the side boards. Pull it off and score from distance.",
                Tip = "Long shot from the side: the far post is the bigger target.",
                Steps = new[] { "Pull it off the boards toward the middle.", "Hard shot at the far post." },
                Build = (f, s, h) =>
                {
                    // On the straight boards: from ~8 m before the goal line they curve into the corner, and you skate
                    // into them. Puck 0.9 m off (centre) so the blade fits behind it: at 0.45 m the blade jammed into
                    // the boards and the game pushed the skater back off the wall (measured headless).
                    var o = new ShotSetup { Start = f.P(s * (f.Half - 2.2f), f.Goal - 10f), Facing = f.F, TimeLimit = 5.5f };
                    o.Puck = f.P(s * (f.Half - 0.9f), f.Goal - 9f);
                    // Shoot from well in off the boards: from closer to the goal line the puck clips the near post, which
                    // stands ~0.5 m out from the goal trigger (measured headless).
                    return Route(o, f.Net, true, f.P(s * (f.Half - 3.5f), f.Goal - 8.6f), f.P(s * (f.Half - 7.5f), f.Goal - 8.5f));
                }
            },
            new Shot
            {
                Id = MixedId, Name = "Mixed",
                Objective = "A random awkward spot every shot.",
                Tip = "Look before you move: the clock only starts when you do.",
                Build = null,   // picks one of the others per shot
            },
        };

        public static int IndexOf(string idOrNumber)
        {
            if (int.TryParse(idOrNumber, out int n)) return n >= 1 && n <= All.Count ? n - 1 : -1;
            return All.FindIndex(d => d.Id.Equals(idOrNumber, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The skater's forehand side: +1 = blade on their right. The stick pivots at the top hand, which
        /// Puck puts at the left shoulder for Right/None (measured on a bot: -0.5 m) and mirrors for Left.</summary>
        public static int Forehand(Player p) => p && p.Handedness == PlayerHandedness.Left ? -1 : 1;
    }
}
