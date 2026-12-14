// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PuckControl
{
    /// <summary>What the maker of a course tells a defender to do.</summary>
    internal static class Minds
    {
        public const int Stand = 0, Patrol = 1, Block = 2, Chase = 3;
        public static readonly string[] Names = { "Stands still", "Side to side", "Guards the net", "Chases the puck" };
        public const float MinSpeed = 0.5f, MaxSpeed = 10f, MinRange = 1f, MaxRange = 20f;
        public static float Speed(int ai) => ai == Patrol ? 3f : ai == Block ? 4.5f : 5.5f;
        public static float Range(int ai) => ai == Patrol ? 3f : 15f;
    }

    /// <summary>Server side: the defenders of the course on the ice that move. They wait on their spots until somebody gets
    /// going, and are back on them for the next attempt. Everything here is in course coordinates (see CourseRules).</summary>
    internal sealed class Defenders : MonoBehaviour
    {
        const float Radius = 0.42f, Accel = 12f, Turn = 400f;
        // reaching for the puck: it has to stay in reach for a moment, so a quick move still gets past
        const float PokeReach = 1.35f, PokeAfter = 0.3f, PokeRest = 1.2f, PokeSpeed = 6f;

        sealed class Guard
        {
            public Item Post;
            public Rigidbody Body;
            public Vector2 At, Speed;
            public float Face, Close, Rest;
            /// <summary>The way round what's in front of them, and when to look again.</summary>
            public Vector2 Via; public float Look;
        }

        readonly List<Guard> guards = new List<Guard>();
        List<Item> solid;
        Frame f;
        float clock, sendAt;
        float[] sent;

        public bool Any => guards.Count > 0;

        public static Defenders On(GameObject root, List<Item> items, Frame f)
        {
            var d = root.AddComponent<Defenders>();
            d.f = f;
            d.solid = items.FindAll(i => i.Kind.Gear || i.K == "mate" || i.Kind.Ends != null || (i.K == "man" && i.Ai == Minds.Stand));
            for (int n = 0; n < items.Count; n++)
            {
                if (items[n].Ai == Minds.Stand) continue;
                var b = root.transform.GetChild(n).gameObject.AddComponent<Rigidbody>();
                b.isKinematic = true; b.useGravity = false;
                b.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                d.guards.Add(new Guard { Post = items[n], Body = b });
            }
            if (d.guards.Exists(g => g.Post.Ai >= Minds.Block)) d.Map();
            d.Reset();
            return d;
        }

        /// <summary>Everybody back on their spot.</summary>
        public void Reset()
        {
            clock = 0f;
            foreach (var g in guards)
            {
                g.At = new Vector2(g.Post.X, g.Post.Z); g.Speed = Vector2.zero; g.Face = g.Post.R; g.Close = g.Rest = g.Look = 0f;
                g.Body.position = World(g.At); g.Body.rotation = Facing(g.Face);
                g.Body.transform.SetPositionAndRotation(World(g.At), Facing(g.Face));
            }
        }

        Vector3 World(Vector2 p) { var w = f.P(p.y, p.x); w.y = Rink.IceY; return w; }
        Quaternion Facing(float deg) => Quaternion.LookRotation(CourseRules.Way(f, deg), Vector3.up);
        Vector2 Course(Vector3 w) => new Vector2(Vector3.Dot(w - f.O, f.F), Vector3.Dot(w - f.O, f.R));

        void FixedUpdate()
        {
            if (guards.Count == 0) return;
            var pucks = new List<(Puck puck, Vector2 net)>();
            bool going = false;
            foreach (var s in Sessions.All)
            {
                if (!CourseHost.Running(s)) continue;
                going = true;
                var p = s.Drills.State == RunState.Running ? s.Drills.CurrentPuck : s.Shooting.CurrentPuck;
                if (p) pucks.Add((p, Course(s.Net.Mouth)));
            }
            float dt = Time.fixedDeltaTime;
            if (going) clock += dt;
            foreach (var g in guards) Move(g, going, pucks, dt);
        }

        void Move(Guard g, bool going, List<(Puck puck, Vector2 net)> pucks, float dt)
        {
            var post = new Vector2(g.Post.X, g.Post.Z);
            Puck puck = null; Vector2 net = default, at = default;
            float near = g.Post.Reach;
            foreach (var p in pucks)
            {
                var q = Course(p.puck.transform.position);
                if ((q - post).magnitude < near) { near = (q - post).magnitude; puck = p.puck; net = p.net; at = q; }
            }

            // the model stands looking back down the course: a piece turned 0 looks toward -x
            Vector2 to = post; float top = g.Post.Pace > 0f ? g.Post.Speed : 3.5f, face = g.Post.R;
            if (!going) top = 0f;
            else if (g.Post.Ai == Minds.Patrol)
            {
                float reach = g.Post.Reach;
                to = CourseRules.ToWorld(g.Post, 0f, reach * Mathf.Sin(clock * g.Post.Speed / reach));
            }
            else if (puck)
            {
                top = g.Post.Speed;
                face = Mathf.Atan2(g.At.y - at.y, g.At.x - at.x) * Mathf.Rad2Deg;
                if (g.Post.Ai == Minds.Block)
                {
                    // as far out from the net as their spot is, but always on the net's side of the puck
                    Vector2 d = at - net;
                    to = net + d.normalized * Mathf.Clamp(Mathf.Min((post - net).magnitude, d.magnitude - 1.2f), 0.9f, 60f);
                }
                else
                {
                    // the stick reaches the puck, the body stays off it
                    Vector2 ahead = at + Course(f.O + puck.Rigidbody.linearVelocity) * 0.25f, d = ahead - g.At;
                    to = ahead - d.normalized * Mathf.Min(0.85f, d.magnitude);
                    Poke(g, puck, at, dt);
                }
                if (g.Post.Range > 0f) to = post + Vector2.ClampMagnitude(to - post, g.Post.Range);
                if ((g.Look -= dt) <= 0f) { g.Look = 0.1f; g.Via = Round(g.At, to); }
                if (!Sees(g.At, to)) to = g.Via;
            }

            Vector2 want = (to - g.At) * 6f;
            want = Vector2.ClampMagnitude(want, top);
            g.Speed = Vector2.MoveTowards(g.Speed, want, Accel * dt);
            Vector2 next = Clear(g, g.At + g.Speed * dt);
            // Keep the tuned patrol or pursuit inside its radius even when braking or taking a detour.
            if (g.Post.Range > 0f) next = post + Vector2.ClampMagnitude(next - post, g.Post.Range);
            g.Speed = Vector2.ClampMagnitude((next - g.At) / dt, top);
            g.At = next;
            g.Face = Mathf.MoveTowardsAngle(g.Face, face, Turn * dt);
            g.Body.MovePosition(World(g.At));
            g.Body.MoveRotation(Facing(g.Face));
        }

        void Poke(Guard g, Puck puck, Vector2 at, float dt)
        {
            g.Rest -= dt;
            bool reach = (at - g.At).magnitude < PokeReach && puck.transform.position.y - Rink.IceY < 0.5f && Open(g.At, at);
            g.Close = reach ? g.Close + dt : 0f;
            if (!reach || g.Close < PokeAfter || g.Rest > 0f) return;
            g.Rest = PokeRest;
            Vector2 d = (at - g.At).normalized;
            var v = f.F * d.x + f.R * d.y;
            puck.Rigidbody.linearVelocity = v * PokeSpeed + Vector3.up * Mathf.Min(0f, puck.Rigidbody.linearVelocity.y);
        }

        /// <summary>The closest spot they can stand: inside the boards, not in a wall, a net or each other.</summary>
        Vector2 Clear(Guard g, Vector2 p)
        {
            p = Solid(p, Body);
            foreach (var o in guards)
                if (o != g && (p - o.At).magnitude < 2f * Body && p != o.At) p = o.At + (p - o.At).normalized * 2f * Body;
            return CourseRules.Within(p, Body + 0.1f);
        }

        const float Body = Radius + 0.05f;

        /// <summary>Pushes a circle out of the walls, the nets and the defenders that stand still.</summary>
        Vector2 Solid(Vector2 p, float r)
        {
            foreach (var i in solid)
            {
                if (Mathf.Abs(p.x - i.X) > 5.5f || Mathf.Abs(p.y - i.Z) > 5.5f) continue;
                var q = CourseRules.ToLocal(i, p.x, p.y);
                if (i.K is "man" or "mate" or "tire")
                {
                    float clear = (i.K == "tire" ? i.Width / 2f : Radius) + r;
                    if (q.magnitude >= clear) continue;
                    q = (q == Vector2.zero ? Vector2.up : q.normalized) * clear;
                }
                else if (i.K == "curve")
                {
                    Vector2 c = new Vector2(-1.5f, 1.5f), d = q - c;
                    if (d.x < 0f || d.y > 0f || Mathf.Abs(d.magnitude - CourseRules.CurveR) >= 0.13f + r) continue;
                    q = c + d.normalized * (CourseRules.CurveR + Mathf.Sign(d.magnitude - CourseRules.CurveR) * (0.13f + r));
                }
                else if (!Out(ref q, i.Kind.Gear ? i.Kind.L / 2f : i.K == "slot" ? 0.25f : 0.13f, i.Width / 2f, r)) continue;
                p = CourseRules.ToWorld(i, q.x, q.y);
            }
            foreach (int side in new[] { -1, 1 })
            {
                var q = new Vector2(p.x - side * (CourseRules.GoalX + 0.6f), p.y);
                if (Out(ref q, 0.6f, 1f, r)) p = new Vector2(q.x + side * (CourseRules.GoalX + 0.6f), q.y);
            }
            return p;
        }

        /// <summary>No wall or net between the two, for a stick.</summary>
        bool Open(Vector2 a, Vector2 b)
        {
            int n = Mathf.CeilToInt((b - a).magnitude / 0.1f);
            for (int k = 1; k < n; k++)
            {
                var p = Vector2.Lerp(a, b, (float)k / n);
                if (Solid(p, 0.03f) != p) return false;
            }
            return true;
        }

        // ---------- round the walls ----------

        // the rink in squares of half a metre; a square is shut when they can't stand in the middle of it
        const float Cell = 0.5f;
        const int Wide = 184, Deep = 91;
        bool[] shut;
        readonly int[] steps = new int[Wide * Deep];
        readonly Queue<int> next = new Queue<int>();

        static int Square(Vector2 p) => Mathf.Clamp(Mathf.RoundToInt(p.x / Cell) + Wide / 2, 0, Wide - 1) + Wide * Mathf.Clamp(Mathf.RoundToInt(p.y / Cell) + Deep / 2, 0, Deep - 1);
        static Vector2 Middle(int s) => new Vector2((s % Wide - Wide / 2) * Cell, (s / Wide - Deep / 2) * Cell);

        void Map()
        {
            shut = new bool[Wide * Deep];
            for (int s = 0; s < shut.Length; s++)
            {
                var p = Middle(s);
                shut[s] = Solid(p, Body) != p || CourseRules.Within(p, Body + 0.1f) != p;
            }
        }

        /// <summary>They can skate straight there.</summary>
        bool Sees(Vector2 a, Vector2 b)
        {
            int n = Mathf.CeilToInt((b - a).magnitude / 0.2f);
            for (int k = 1; k <= n; k++)
            {
                var p = Vector2.Lerp(a, b, (float)k / n);
                if ((Solid(p, Body) - p).sqrMagnitude > 0.01f) return false;
            }
            return true;
        }

        /// <summary>The open square nearest to a spot, so on the same side of a wall.</summary>
        int Nearest(Vector2 p)
        {
            int best = -1, at = Square(p); float near = 99f;
            for (int z = -3; z <= 3; z++)
                for (int x = -3; x <= 3; x++)
                {
                    int s = at + x + z * Wide;
                    if (s < 0 || s >= shut.Length || shut[s]) continue;
                    float d = (Middle(s) - p).sqrMagnitude;
                    if (d < near) { near = d; best = s; }
                }
            return best;
        }

        /// <summary>Where to head first to get there: the last spot they can skate straight to on the shortest way round.
        /// Straight at it when there is no way.</summary>
        Vector2 Round(Vector2 from, Vector2 to)
        {
            if (Sees(from, to)) return to;
            int a = Nearest(from), b = Nearest(to);
            if (a < 0 || b < 0) return to;
            for (int s = 0; s < steps.Length; s++) steps[s] = -1;
            next.Clear(); next.Enqueue(b); steps[b] = 0;
            while (next.Count > 0 && steps[a] < 0)
            {
                int s = next.Dequeue();
                foreach (int n in Beside(s)) if (steps[n] < 0 && !shut[n]) { steps[n] = steps[s] + 1; next.Enqueue(n); }
            }
            if (steps[a] < 0) return to;
            int best = a;
            for (int s = a; s != b;)
            {
                foreach (int n in Beside(s)) if (steps[n] == steps[s] - 1) { s = n; break; }
                if (!Sees(from, Middle(s))) break;
                best = s;
            }
            return Middle(best);
        }

        static IEnumerable<int> Beside(int s)
        {
            int x = s % Wide, z = s / Wide;
            if (x > 0) yield return s - 1;
            if (x < Wide - 1) yield return s + 1;
            if (z > 0) yield return s - Wide;
            if (z < Deep - 1) yield return s + Wide;
        }

        /// <summary>Pushes a circle out of a box round the middle. False: it wasn't in it.</summary>
        static bool Out(ref Vector2 q, float x, float z, float r)
        {
            var c = new Vector2(Mathf.Clamp(q.x, -x, x), Mathf.Clamp(q.y, -z, z));
            Vector2 d = q - c;
            if (d.sqrMagnitude >= r * r) return false;
            if (d.sqrMagnitude > 1e-6f) q = c + d.normalized * r;
            else q.x = (q.x < 0f ? -1f : 1f) * (x + r);
            return true;
        }

        // ---------- telling everybody ----------

        const int PerSecond = 30;

        void Update()
        {
            if (guards.Count == 0 || Time.unscaledTime < sendAt) return;
            sendAt = Time.unscaledTime + 1f / PerSecond;
            var now = Where();
            if (sent != null && now.SequenceEqual(sent)) return;
            sent = now;
            Sessions.Broadcast(Message());
        }

        float[] Where() => guards.SelectMany(g => new[] { Cm(g.At.x), Cm(g.At.y), Mathf.Round(g.Face) }).ToArray();
        static float Cm(float v) => Mathf.Round(v * 100f) / 100f;

        /// <summary>Where they are: x, z and the way they're turned, for each one that moves, in the course's own order.</summary>
        public Msg Message() => new Msg { t = "defenders", at = Where() };
    }
}
