// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PuckControl
{
    /// <summary>Server side: the one course (or shot of a pack) standing on this server's ice, as solid pieces. It goes up when somebody
    /// starts it, comes down when nobody is running it any more, and every modded client is told so it can draw it.</summary>
    internal static class CourseHost
    {
        public static Course Now { get; private set; }
        static string key, code;
        static int shot;
        static GameObject solid;
        static Defenders defenders;

        static bool UsedBy(Session s) => s.Drills.State != RunState.Idle && s.Drills.Drill?.Course != null || s.Shooting.State != RunState.Idle && s.Shooting.Pack != null;

        /// <summary>They're on the move in it (not waiting to start, not looking at the result).</summary>
        public static bool Running(Session s) => s.Drills.State == RunState.Running && s.Drills.Drill?.Course != null || s.Shooting.State == RunState.Running && s.Shooting.Pack != null;

        /// <summary>A new attempt: the defenders go back to their spots, unless somebody else is in the middle of a run.</summary>
        public static void Restart(Session who)
        {
            if (defenders && !Sessions.All.Any(s => s != who && Running(s))) defenders.Reset();
        }

        public static bool Put(Course c, Frame f, Session who, out string error, int at = 0)
        {
            error = null;
            string k = c.Key;
            bool same = solid && k == key;
            // a pack's shots take turns on the ice, so one player has it at a time
            if (solid && (!same || c.Multi) && Sessions.All.Any(s => s != who && UsedBy(s))) { error = $"{Now.Name} is on the ice. " + (Now.Multi ? "Wait until it's free." : "Join it, or wait until it's free."); return false; }
            if (same && at == shot) return true;
            Down(false);
            solid = Pieces.Solid(c.At(at).Items, f);
            shot = at;
            if (!solid) { error = "The course couldn't be built on this rink."; return false; }
            defenders = Defenders.On(solid, c.Items, f);
            Now = c; key = k; code = c.ToCode();
            Sessions.Broadcast(Message());
            return true;
        }

        public static void Sweep()
        {
            if (Now != null && (!solid || !Sessions.All.Any(UsedBy))) Down(true);
        }

        static void Down(bool tell)
        {
            if (solid) { solid.SetActive(false); Object.Destroy(solid); }   // off at once: Destroy waits for the end of the frame
            bool was = Now != null;
            solid = null; defenders = null; Now = null; key = code = null;
            if (was && tell) Sessions.Broadcast(Message());
        }

        public static void Clear() => Down(false);

        /// <summary>Someone new with the mod: what's on the ice, and where its defenders have got to.</summary>
        public static void Tell(ulong client)
        {
            if (Now == null) return;
            Net.ToClient(client, Message());
            if (defenders && defenders.Any) Net.ToClient(client, defenders.Message());
        }

        /// <summary>What's on the ice (no code = nothing).</summary>
        public static Msg Message() => new Msg { t = "course", course = code, index = code != null && Now.Multi ? shot : (int?)null };
    }

    /// <summary>Client side: a course as drawn, in the builder and on the ice.</summary>
    internal sealed class CourseScene
    {
        public readonly Transform Root;
        readonly List<Transform> cones = new List<Transform>();
        readonly List<(MeshRenderer r, string id)> steps = new List<(MeshRenderer, string)>();
        (MeshRenderer r, string id) end;
        readonly List<(Transform t, Vector3 at, Quaternion face)> guards = new List<(Transform, Vector3, Quaternion)>();
        Vector3 start;
        int step = -2, down;

        public CourseScene(Course c, Frame f)
        {
            Root = Pieces.Root("PuckControl_Course", f);
            foreach (var i in c.Items)
            {
                if (c.IsDrill && i.K == "puck")
                {
                    if (i.V > 0f) Pieces.Passer(i, Root);
                    continue;
                }
                if (c.IsPack && i.Kind.One != null) continue;   // whoever is shooting sees their own spot and the puck
                var t = Pieces.Build(i, Root, skater: false).transform;
                if (i.K == "start") start = t.position;
                if (i.Ai != 0) guards.Add((t, t.localPosition, t.localRotation));
                if (i.K == "cone") cones.Add(t);
                else if (i.Kind.Loop != 0) cones.Add(t.Find("cone"));
                if (i.Kind.Step) steps.Add((t.Find("shape").GetComponent<MeshRenderer>(), i.K));
                if (i.Kind.One == "end") end = (t.Find("shape").GetComponent<MeshRenderer>(), i.K);
            }
            if (!c.IsPack) Pieces.Dashes(CourseRules.Route(c.Items), Root);
        }

        /// <summary>Where the server has the defenders now (see Defenders.Message).</summary>
        public void Guards(float[] at)
        {
            if (at == null || at.Length != guards.Count * 3) return;   // of another course: this one's follow
            for (int i = 0; i < guards.Count; i++)
                guards[i] = (guards[i].t, Pieces.Local(at[i * 3], 0f, at[i * 3 + 1]), Quaternion.Euler(0f, at[i * 3 + 2], 0f));
        }

        /// <summary>Each frame: glide to there. A long way off means back to their spot, at once.</summary>
        public void Tick()
        {
            float k = 1f - Mathf.Exp(-Time.deltaTime * 18f);
            foreach (var (t, at, face) in guards)
                if ((t.localPosition - at).sqrMagnitude > 4f) t.SetLocalPositionAndRotation(at, face);
                else t.SetLocalPositionAndRotation(Vector3.Lerp(t.localPosition, at, k), Quaternion.Slerp(t.localRotation, face, k));
        }

        /// <summary>Passed gates lose their light, the next one is bright, the rest are dim. step -1: all bright (you're watching).</summary>
        public void Show(int now, ICollection<int> hit)
        {
            if (now != step)
            {
                step = now;
                for (int i = 0; i < steps.Count; i++) Pieces.Light(steps[i].r, steps[i].id, now < 0 || i == now ? 1f : i < now ? 0f : 0.4f);
                if (end.r) Pieces.Light(end.r, end.id, now < 0 || now >= steps.Count ? 1f : 0.4f);
            }
            if (hit.Count == down) return;
            down = hit.Count;
            for (int i = 0; i < cones.Count; i++)
            {
                var t = cones[i];
                Stand(t);
                if (!hit.Contains(i)) continue;
                Vector3 away = Pack.Flat(t.position - start).normalized;
                if (away == Vector3.zero) away = Vector3.forward;
                t.rotation = Quaternion.LookRotation(away, Vector3.up);
                t.RotateAround(t.position + away * 0.2f, t.right, 90f + 11f);   // over its base's edge, onto its side
            }
        }

        readonly Dictionary<Transform, (Vector3, Quaternion)> stood = new Dictionary<Transform, (Vector3, Quaternion)>();
        void Stand(Transform t)
        {
            if (stood.TryGetValue(t, out var p)) t.SetLocalPositionAndRotation(p.Item1, p.Item2);
            else stood[t] = (t.localPosition, t.localRotation);
        }

        public void Destroy() { if (Root) Object.Destroy(Root.gameObject); }
    }
}
