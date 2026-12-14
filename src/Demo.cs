// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PuckControl
{
    /// <summary>How the game holds a stick: where the hands and the aim ray sit on a skater and where the blade is on
    /// the stick. Read off a real skater, so the demo's stick sits in the hands the way yours does.</summary>
    internal readonly struct StickGrip
    {
        /// <summary>In the skater's frame, for a right-hander (a left-hander's is mirrored).</summary>
        readonly Vector3 eye, hands;
        /// <summary>Where the blade is in the stick's own frame.</summary>
        readonly Vector3 blade;
        readonly float reach;
        static readonly System.Reflection.FieldInfo
            Eye = AccessTools.Field(typeof(StickPositioner), "raycastOriginInitialLocalPosition"),
            Hands = AccessTools.Field(typeof(StickPositioner), "bladeTargetFocusPointInitialLocalPosition"),
            Reach = AccessTools.Field(typeof(StickPositioner), "maximumReach");

        public StickGrip(Player p)
        {
            // measured on a Puck B1572 bot, for when the game renames these
            eye = new Vector3(-0.5f, 1.5f, 0.3f); hands = new Vector3(-0.5f, 1f, 0f); blade = new Vector3(0f, 0.12f, 1.33f); reach = 2.5f;
            var s = p ? p.StickPositioner : null;
            if (s && Eye != null && Hands != null && Reach != null)
            {
                eye = (Vector3)Eye.GetValue(s); hands = (Vector3)Hands.GetValue(s); reach = (float)Reach.GetValue(s);
            }
            var stick = GhostView.StickSource(p);
            if (stick) blade = stick.InverseTransformPoint(p.Stick.BladeHandlePosition);
        }

        /// <summary>How far along the ice the blade can get from the aim ray's origin.</summary>
        public float FlatReach => Mathf.Sqrt(Mathf.Max(0f, reach * reach - eye.y * eye.y));

        public Vector3 Blade => blade;

        public float FlatDistance(Vector3 body, Quaternion turn, Vector3 at, int hand) => Pack.Flat(body + turn * Side(eye, hand) - at).magnitude;

        /// <summary>The stick for a skater at `body` with the blade at `at`: the same sum as StickPositioner.GetStickPose.</summary>
        public (Vector3 pos, Quaternion rot) Pose(Vector3 body, Quaternion turn, Vector3 at, int hand)
        {
            Vector3 from = body + turn * Side(eye, hand), away = Pack.Flat(from - at);
            Vector3 grip = body + turn * Side(hands, hand) + away.normalized * (reach - away.magnitude);
            var rot = Quaternion.LookRotation(at - grip);
            return (at - rot * blade, rot);
        }

        static Vector3 Side(Vector3 v, int hand) => new Vector3(v.x * hand, v.y, v.z);
    }

    /// <summary>The worked example of a shot, acted out: a GhostRun of a skater who carries the puck along the spot's
    /// example route (or waits for the pass), winds up and shoots at the spot's aim point.</summary>
    internal static class Demo
    {
        const float Step = 1f / 60f, Ready = 0.35f, CarrySpeed = 3.2f, WindUp = 0.24f, Sweep = 0.14f, ShotSpeed = 16f, Hold = 1f;
        /// <summary>The blade draws the puck this far back from the shooting point and lets go this far past it.</summary>
        const float Draw = 0.35f;
        /// <summary>Puck to blade centre, so the blade is behind the puck and not through it.</summary>
        const float BladeGap = 0.14f;
        /// <summary>Where the puck is when you shoot, from your skates: ahead and to your forehand side.</summary>
        const float ShootDistance = 1.3f, ShootAngle = 24f;

        /// <summary>The route with its corners rounded.</summary>
        public static List<Vector3> Route(ShotSetup o)
        {
            var p = new List<Vector3>(o.Path);
            for (int pass = 0; pass < 3 && p.Count > 2; pass++)
            {
                var q = new List<Vector3> { p[0] };
                for (int i = 0; i < p.Count - 1; i++)
                {
                    if (i > 0) q.Add(Vector3.Lerp(p[i], p[i + 1], 0.25f));
                    if (i < p.Count - 2) q.Add(Vector3.Lerp(p[i], p[i + 1], 0.75f));
                }
                q.Add(p[p.Count - 1]);
                p = q;
            }
            return p;
        }

        public static GhostRun Build(ShotSetup o, Frame f, int hand, StickGrip grip)
        {
            var route = Route(o);
            float length = 0f;
            for (int i = 1; i < route.Count; i++) length += Pack.Flat(route[i] - route[i - 1]).magnitude;
            float carry = o.IsPass ? length / o.PuckVelocity.magnitude : Mathf.Max(0.5f, length / CarrySpeed);
            Vector3 shot = Pack.Flat(o.Aim - o.ShootFrom).normalized;
            Vector3 drawn = o.ShootFrom - shot * Draw, release = o.ShootFrom + shot * (o.IsPass ? 0f : Draw);
            // a pass is hit first time: the wind-up is over and the sweep meets it as it arrives
            float sweepAt = o.IsPass ? Ready + carry - Sweep : Ready + carry + WindUp, releaseAt = sweepAt + Sweep;
            float flight = Pack.Flat(o.Aim - release).magnitude / ShotSpeed, end = releaseAt + flight + Hold;

            float yaw0 = Yaw(o.Facing), turn = Mathf.DeltaAngle(yaw0, Yaw(shot));
            if (Mathf.Abs(turn) > 150f && Mathf.Sign(turn) != hand) turn += 360f * hand;   // all the way round: with the puck on the forehand
            Vector3 start = Quaternion.Inverse(Turn(yaw0)) * Pack.Flat(route[0] - o.Start);
            float angle0 = Yaw(start), far0 = start.magnitude;
            if (Mathf.Abs(angle0) > 150f) angle0 = Mathf.Abs(angle0) * hand;   // from behind you: round your forehand side

            var space = new GhostSpace(f);
            var s = new List<float>((int)(end / Step + 2) * GhostRun.Stride);
            for (float t = 0f; t <= end; t += Step)
            {
                float k = Mathf.Clamp01((t - Ready) / carry), e = Mathf.SmoothStep(0f, 1f, k);
                float back = Mathf.SmoothStep(0f, 1f, (t - (sweepAt - WindUp)) / WindUp), go = Mathf.Clamp01((t - sweepAt) / Sweep);
                go *= go;   // the blade speeds up into the shot

                Vector3 puck = t >= releaseAt ? Vector3.Lerp(release, o.Aim, (t - releaseAt) / flight)
                             : t >= sweepAt && !o.IsPass ? Vector3.Lerp(drawn, release, go)
                             : t >= Ready + carry ? Vector3.Lerp(o.ShootFrom, drawn, back)
                             : Along(route, length * (o.IsPass ? k : e));

                // the skater keeps the puck on the stick: where the skates are follows from where the puck is
                Vector3 body; float yaw;
                if (o.IsPass) { body = o.Start; yaw = yaw0; }
                else
                {
                    yaw = yaw0 + turn * e;
                    Vector3 held = t < Ready + carry ? puck : o.ShootFrom;
                    body = held - Turn(yaw + Mathf.Lerp(angle0, ShootAngle * hand, e)) * Vector3.forward * Mathf.Lerp(far0, ShootDistance, e);
                }
                float after = Mathf.SmoothStep(0f, 1f, (t - releaseAt) / 0.2f), settle = Mathf.SmoothStep(0f, 1f, (t - releaseAt - 0.35f) / 0.5f);
                yaw += hand * (14f * back - 26f * Mathf.Max(go, 0f) + 12f * settle);   // shoulders open, then follow the shot round
                body += shot * (0.15f * go);

                Vector3 blade;
                if (t >= releaseAt) blade = release + shot * (0.45f * after * (1f - settle)) + Vector3.up * (0.3f * after * (1f - settle));
                else if (o.IsPass) blade = Vector3.Lerp(o.ShootFrom, o.ShootFrom - shot * 0.6f + Vector3.up * 0.15f, back * (1f - go));
                else blade = puck;
                blade -= shot * BladeGap;

                var turned = Turn(yaw);
                body.y = Rink.IceY; blade.y = Mathf.Max(Rink.IceY, blade.y); puck.y = Rink.IceY + 0.05f;
                var stick = grip.Pose(body, turned, blade, hand);
                s.Add(t);
                Add(s, space.Local(body)); Add(s, space.Local(turned));
                Add(s, space.Local(stick.pos)); Add(s, space.Local(stick.rot));
                Add(s, space.Local(puck));
            }
            return new GhostRun { Time = end, S = s.ToArray() };
        }

        static Vector3 Along(List<Vector3> p, float d)
        {
            for (int i = 1; i < p.Count; i++)
            {
                float leg = Pack.Flat(p[i] - p[i - 1]).magnitude;
                if (d <= leg) return Vector3.Lerp(p[i - 1], p[i], leg > 1e-4f ? d / leg : 1f);
                d -= leg;
            }
            return p[p.Count - 1];
        }

        static float Yaw(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
        static Quaternion Turn(float yaw) => Quaternion.Euler(0f, yaw, 0f);
        static void Add(List<float> s, Vector3 v) { s.Add(v.x); s.Add(v.y); s.Add(v.z); }
        static void Add(List<float> s, Quaternion r) { s.Add(r.x); s.Add(r.y); s.Add(r.z); s.Add(r.w); }
    }
}
