// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PuckControl
{
    /// <summary>A line on the ice the puck has to cross, in order.</summary>
    internal sealed class Gate
    {
        public Vector3 A, B;
        /// <summary>Where a good line crosses the gate. Used for the route length (par times) and the self-test path.</summary>
        public Vector3 Ideal;
        /// <summary>Which numbered step of a course this belongs to: a loop is several gates but one step.</summary>
        public int Step;
        public float ReturnSpeed;   // non-zero for a give-and-go target at Ideal
        public Gate(Vector3 a, Vector3 b) { A = a; B = b; Ideal = (a + b) * 0.5f; }
        public Gate(Vector3 a, Vector3 b, Vector3 ideal) { A = a; B = b; Ideal = ideal; }
        public Vector3 Mid => (A + B) * 0.5f;
    }

    internal sealed class Layout
    {
        public Vector3 Start, Facing;
        public readonly List<Vector3> Cones = new List<Vector3>();
        public readonly List<Gate> Gates = new List<Gate>();
        public bool FinishInNet;
        public bool HasLane;
        public Vector3 LaneA, LaneB;
        public float LaneHalfWidth;
        public int Dribbles;
        public float PathLength;
        /// <summary>A course: how many steps its gates come in.</summary>
        public int Steps;
    }

    /// <summary>Drill coordinates: x = metres to the right, z = metres toward the target net, from centre ice.</summary>
    internal sealed class Frame
    {
        public Vector3 O, F, R;
        public float Goal;     // centre ice -> target goal line
        public float End;      // centre ice -> end boards behind the target net
        public float Half;     // centre ice -> side boards
        public NetInfo Net;

        public Frame(NetInfo net)
        {
            Net = net;
            O = Rink.Center;
            F = net.Out;
            R = Vector3.Cross(Vector3.up, F);
            Goal = Vector3.Dot(net.Mouth - O, F);
            End = Rink.HalfAlong(F);
            Half = Rink.HalfAcross(F);
        }

        public Vector3 P(float x, float z) => O + R * x + F * z;
        /// <summary>Keep a lateral offset at least `margin` metres from the side boards.</summary>
        public float X(float x, float margin = 3f) => Mathf.Clamp(x, -(Half - margin), Half - margin);
    }

    internal sealed class Drill
    {
        public string Id, Name, Objective, Tip;
        public Func<Frame, Layout> Build;
        /// <summary>Par times (s). Measured, not guessed: see `Par` in Pack and the PUCKCONTROL_PACE check.</summary>
        public float Silver, Gold;
        /// <summary>Set when this is a course somebody built rather than one of the drills below.</summary>
        public Course Course;
    }

    internal static class Pack
    {
        public const string Title = "Puck Academy";
        /// <summary>The Workshop page (the rating prompt opens it).</summary>
        public const string WorkshopUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=3835606855";
        public const string WorkshopId = "3835606855";
        public static readonly string Version = typeof(Pack).Assembly.GetName().Version.ToString(3);

        /// <summary>Finishing = bronze, under the silver time = silver, under the gold time with no cones hit = gold.</summary>
        public static Medal MedalFor(Drill d, float time, int cones) =>
            time <= d.Gold && cones == 0 ? Medal.Gold : time <= d.Silver ? Medal.Silver : Medal.Bronze;

        // Par times are measured, not guessed. PUCKCONTROL_PACE=1 has a bot skate every drill on real inputs (the
        // game's skating physics and sprint stamina, puck carried for it) and times it with the real runner.
        // That bot skates about as fast as a practised player: the dev's bests sat within +-15% of it on the
        // drills they had practised. Gold is roughly a clean run at that pace (x1.1-1.2); silver about x1.6.
        // Bot times, Nov 2026: push 6.0  carry 7.4  left 10.0-10.9  right 10.2-14.0  snake 16.8 weaving / 4.9 deking
        //   eight 17.8-18.0 at best (its other runs fumble the switch between loops, up to 26)
        //   behind 9.0-9.8  circuit 23.8 weaving / 16.7 deking  (hands not measured: needs dribbles)
        // Snake gold 13 s: a deke run does it in 4.9 s, a weave about 9% faster than the dev's 14.3 s (bot weaves worse).

        public static readonly List<Drill> Drills = new List<Drill>
        {
            new Drill
            {
                Id = "push", Name = "First Push",
                Gold = 7, Silver = 10,
                Objective = "Push the puck from centre ice into the net.",
                Tip = "Tap A / D to steer, don't hold W. Flat blade. Puck in your skates? Tap Alt and let it slide back out.",
                Build = f =>
                {
                    var l = new Layout { Start = f.P(0, 0), Facing = f.F, FinishInNet = true };
                    l.PathLength = f.Goal;
                    return l;
                }
            },
            new Drill
            {
                Id = "carry", Name = "Straight Carry",
                Gold = 9, Silver = 12,
                Objective = "Carry the puck through every gate without leaving the lane.",
                Tip = "Open the blade a notch (scroll), poke the puck ahead, then skate onto it. No turning.",
                Build = f =>
                {
                    float x = f.X(-6f), z0 = -f.Goal * 0.6f, z1 = f.Goal * 0.6f;
                    var l = new Layout { Start = f.P(x, z0 - 3f), Facing = f.F };
                    for (int i = 1; i <= 4; i++)
                    {
                        float z = Mathf.Lerp(z0, z1, i / 4f);
                        l.Gates.Add(new Gate(f.P(x - 1.75f, z), f.P(x + 1.75f, z)));
                    }
                    Lane(l, f.P(x, z0 - 3f), f.P(x, z1), 2f);
                    return l;
                }
            },
            new Drill
            {
                Id = "left", Name = "Left Turns",
                Gold = 12, Silver = 16,
                Objective = "Circle the cone twice, turning left. Puck stays on your stick.",
                Tip = "Left is the easy side. Ease off W, hold A, keep the puck out in front of you.",
                Build = f =>
                {
                    Vector3 c = f.P(0, -f.Goal * 0.3f);
                    var l = new Layout { Start = c + f.R * 3f, Facing = f.F };
                    l.Cones.Add(c);
                    Loop(l, f, c, +1, 2, 0.6f, 10f, 3f);
                    return l;
                }
            },
            new Drill
            {
                Id = "right", Name = "Right Turns",
                Gold = 12, Silver = 16,
                Objective = "Circle the cone twice, turning right. Puck stays on your stick.",
                Tip = "Same as left, mirrored. Scroll to open the blade so the puck doesn't slide off the toe.",
                Build = f =>
                {
                    Vector3 c = f.P(0, -f.Goal * 0.3f);
                    var l = new Layout { Start = c - f.R * 3f, Facing = f.F };
                    l.Cones.Add(c);
                    Loop(l, f, c, -1, 2, 0.6f, 10f, 3f);
                    return l;
                }
            },
            new Drill
            {
                Id = "snake", Name = "Snake",
                Gold = 13, Silver = 17,
                Objective = "Weave through the cones: left of the first, right of the next...",
                Tip = "Small A / D taps around each cone. Going for gold? Skate straight and pull the puck around the cones with your stick.",
                Build = f =>
                {
                    float z0 = -f.Goal * 0.5f;
                    var l = new Layout { Start = f.P(0, z0 - 7f), Facing = f.F };
                    for (int i = 0; i < 5; i++)
                    {
                        float z = z0 + i * 5f, s = i % 2 == 0 ? -1f : 1f;
                        l.Cones.Add(f.P(0, z));
                        l.Gates.Add(new Gate(f.P(s * 0.45f, z), f.P(s * 4.5f, z), f.P(s * 1.5f, z)));
                    }
                    float zf = z0 + 4 * 5f + 5f;
                    l.Gates.Add(new Gate(f.P(-4f, zf), f.P(4f, zf)));
                    return l;
                }
            },
            new Drill
            {
                Id = "eight", Name = "Figure 8",
                Gold = 20, Silver = 27,
                Objective = "Loop left around the left cone, then right around the right cone.",
                Tip = "Switch which way you lean at the middle. Keep the puck in front, not beside you.",
                Build = f =>
                {
                    Vector3 m = f.P(0, -f.Goal * 0.25f);
                    Vector3 a = m - f.R * 7f, b = m + f.R * 7f;
                    var l = new Layout { Start = m - f.F * 2f, Facing = f.F };
                    l.Cones.Add(a); l.Cones.Add(b);
                    Loop(l, f, a, +1, 1, 0.6f, 6.6f, 3.5f);
                    Loop(l, f, b, -1, 1, 0.6f, 6.6f, 3.5f);
                    return l;
                }
            },
            new Drill
            {
                Id = "hands", Name = "Stickhandle Lane",
                Gold = 9, Silver = 13,
                Objective = "Glide down the lane pushing the puck forehand to backhand. 8 dribbles.",
                Tip = "Mouse left-right: every time your stick sends the puck the other way is one dribble. Short moves count too.",
                Build = f =>
                {
                    float x = f.X(6f), z0 = -f.Goal * 0.35f, z1 = f.Goal * 0.35f;
                    var l = new Layout { Start = f.P(x, z0 - 2f), Facing = f.F, Dribbles = 8 };
                    l.Gates.Add(new Gate(f.P(x - 3f, z1), f.P(x + 3f, z1)));
                    Lane(l, f.P(x, z0 - 2f), f.P(x, z1), 3f);
                    return l;
                }
            },
            new Drill
            {
                Id = "behind", Name = "Behind the Net",
                Gold = 10, Silver = 14,
                Objective = "Take the puck down the left, around behind the net, and tuck it in.",
                Tip = "Go wide around the net and slow down behind it. Come out front before you shoot.",
                Build = f =>
                {
                    float g = f.Goal, side = f.Net.Side + 0.4f, back = f.End - 0.8f;   // the gates stop short of the frame
                    var l = new Layout { Start = f.P(-5f, g - 12f), Facing = f.F, FinishInNet = true };
                    float zs = g + 0.6f;
                    l.Gates.Add(new Gate(f.P(-side, zs), f.P(-(side + 4.5f), zs)));
                    float behind = g + f.Net.Back + 0.4f;
                    if (back > behind + 0.8f) l.Gates.Add(new Gate(f.P(0, behind), f.P(0, back)));
                    l.Gates.Add(new Gate(f.P(side, zs), f.P(side + 4.5f, zs)));
                    return l;
                }
            },
            new Drill
            {
                Id = "circuit", Name = "Final: Control Circuit",
                Gold = 20, Silver = 28,
                Objective = "Snake 3 cones, loop the 4th cone left, then score.",
                Tip = "Everything at once. Slow is smooth, smooth is fast.",
                Build = f =>
                {
                    float z0 = -f.Goal * 0.6f;
                    var l = new Layout { Start = f.P(0, z0 - 6f), Facing = f.F, FinishInNet = true };
                    for (int i = 0; i < 3; i++)
                    {
                        float z = z0 + i * 5f, s = i % 2 == 0 ? -1f : 1f;
                        l.Cones.Add(f.P(0, z));
                        l.Gates.Add(new Gate(f.P(s * 0.45f, z), f.P(s * 4.5f, z), f.P(s * 1.5f, z)));
                    }
                    Vector3 c = f.P(-3f, z0 + 18f);
                    l.Cones.Add(c);
                    Loop(l, f, c, +1, 1, 0.6f, 8f, 3f);
                    return l;
                }
            },
        };

        /// <summary>Gates radiating out of a cone, one every 45 degrees, so the only way through is around it.
        /// side +1 = cone on your left (left turns), -1 = cone on your right.</summary>
        /// Gates reach `outer` metres so a wide beginner circle still counts; `ideal` is the radius of a good line.
        static void Loop(Layout l, Frame f, Vector3 cone, int side, int laps, float inner, float outer, float ideal)
        {
            for (int k = 1; k <= 8 * laps; k++)
            {
                float a = k * 45f * Mathf.Deg2Rad;
                Vector3 dir = f.R * (side * Mathf.Cos(a)) + f.F * Mathf.Sin(a);
                l.Gates.Add(new Gate(cone + dir * inner, cone + dir * outer, cone + dir * ideal));
            }
        }

        static void Lane(Layout l, Vector3 a, Vector3 b, float halfWidth)
        {
            l.HasLane = true; l.LaneA = a; l.LaneB = b; l.LaneHalfWidth = halfWidth;
        }

        public static Layout BuildLayout(Drill d, Frame f)
        {
            var l = d.Build(f);
            if (l.PathLength <= 0f)
            {
                Vector3 p = l.Start; float len = 0f;
                foreach (var g in l.Gates) { len += Flat(g.Ideal - p).magnitude; p = g.Ideal; }
                if (l.FinishInNet) len += Flat(f.Net.Mouth - p).magnitude;
                l.PathLength = len;
            }
            return l;
        }

        public static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        public static int IndexOf(string idOrNumber)
        {
            if (int.TryParse(idOrNumber, out int n)) return n >= 1 && n <= Drills.Count ? n - 1 : -1;
            return Drills.FindIndex(d => d.Id.Equals(idOrNumber, StringComparison.OrdinalIgnoreCase));
        }
    }
}
