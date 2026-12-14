// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using UnityEngine;

namespace PuckControl
{
    internal sealed class NetInfo
    {
        public Vector3 Mouth;     // centre of the goal line between the posts, at ice height
        public Vector3 Out;       // unit axis from centre ice toward this net's end
        public Vector3 Right;
        public float HalfWidth = 0.9f;
        public float Height = 1.2f;
        public float Depth = 1.2f;   // how far past the goal line counts as a goal (the trigger itself is a thin sheet)
        /// <summary>The frame and mesh you see, from the goal line: back, and out to each side at the widest.
        /// Much bigger than the trigger (B1572: 1.5 m deep and 1.82 m to a side).</summary>
        public float Back = 1.5f, Side = 1.85f;
    }

    /// <summary>Measures the loaded rink once (centre, size, ice height, nets).</summary>
    internal static class Rink
    {
        public static Vector3 Center;
        public static float HalfX = 15f, HalfZ = 30f, IceY;
        public static readonly List<NetInfo> Nets = new List<NetInfo>();
        static Level measured;
        static int boardsMask;

        public static bool Ensure()
        {
            var level = Object.FindFirstObjectByType<Level>();
            if (!level) return false;
            if (level == measured && Nets.Count > 0) return true;

            int boards = LayerMask.NameToLayer("Boards");
            boardsMask = boards >= 0 ? 1 << boards : ~0;
            int ice = LayerMask.NameToLayer("Ice");
            Vector3 c = level.Bounds.size != Vector3.zero ? level.Bounds.center : Vector3.zero;
            IceY = 0f;
            if (ice >= 0 && Physics.Raycast(new Vector3(c.x, c.y + 50f, c.z), Vector3.down, out var hit, 200f, 1 << ice, QueryTriggerInteraction.Ignore))
                IceY = hit.point.y;

            Vector3 o = new Vector3(c.x, IceY + 0.3f, c.z);
            Vector3 ext = level.Bounds.size != Vector3.zero ? level.Bounds.extents : new Vector3(15f, 0f, 30f);
            float px = Cast(o, Vector3.right, ext.x), nx = Cast(o, Vector3.left, ext.x);
            float pz = Cast(o, Vector3.forward, ext.z), nz = Cast(o, Vector3.back, ext.z);
            HalfX = (px + nx) * 0.5f;
            HalfZ = (pz + nz) * 0.5f;
            Center = new Vector3(c.x + (px - nx) * 0.5f, IceY, c.z + (pz - nz) * 0.5f);

            Nets.Clear();
            var triggers = Object.FindObjectsByType<GoalTrigger>(FindObjectsSortMode.None);
            foreach (var goal in Object.FindObjectsByType<Goal>(FindObjectsSortMode.None))
            {
                Vector3 d = goal.transform.position - Center; d.y = 0f;
                Vector3 axis = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? new Vector3(Mathf.Sign(d.x), 0, 0) : new Vector3(0, 0, Mathf.Sign(d.z));
                var n = new NetInfo { Out = axis, Right = Vector3.Cross(Vector3.up, axis) };
                n.Mouth = new Vector3(goal.transform.position.x, IceY, goal.transform.position.z);
                foreach (var t in triggers)
                {
                    if (t.GetComponentInParent<Goal>() != goal) continue;
                    var col = t.GetComponent<Collider>();
                    if (!col) continue;
                    Bounds b = col.bounds;
                    Vector3 m = b.center - Vector3.Scale(b.extents, axis);
                    n.Mouth = new Vector3(m.x, IceY, m.z);
                    n.HalfWidth = Mathf.Abs(Vector3.Dot(b.extents, new Vector3(Mathf.Abs(n.Right.x), 0, Mathf.Abs(n.Right.z))));
                    n.Height = Mathf.Max(0.5f, b.max.y - IceY);
                    n.Depth = Mathf.Max(0.5f, 2f * Mathf.Abs(Vector3.Dot(b.extents, new Vector3(Mathf.Abs(axis.x), 0, Mathf.Abs(axis.z)))));
                }
                foreach (var col in goal.GetComponentsInChildren<Collider>())
                {
                    if (col.isTrigger) continue;
                    Vector3 e = col.bounds.extents, at = col.bounds.center - n.Mouth;
                    n.Back = Mathf.Max(n.Back, Vector3.Dot(at, n.Out) + Mathf.Abs(Vector3.Dot(e, n.Out)));
                    n.Side = Mathf.Max(n.Side, Mathf.Abs(Vector3.Dot(at, n.Right)) + Mathf.Abs(Vector3.Dot(e, n.Right)));
                }
                Nets.Add(n);
            }
            measured = level;
            Debug.Log($"[PuckControl] Rink centre {Center}, half {HalfX:0.0} x {HalfZ:0.0}, ice {IceY:0.00}, {Nets.Count} nets");
            foreach (var n in Nets)
                Debug.Log($"[PuckControl]   net mouth {n.Mouth} out {n.Out} {n.HalfWidth * 2f:0.00}m wide x {n.Height:0.00}m high, frame {n.Back:0.00}m back and {n.Side:0.00}m to a side");
            return Nets.Count > 0;
        }

        static float Cast(Vector3 o, Vector3 dir, float fallback) =>
            Physics.Raycast(o, dir, out var hit, 200f, boardsMask, QueryTriggerInteraction.Ignore) ? hit.distance : fallback;

        public static float HalfAlong(Vector3 axis) => Mathf.Abs(axis.x) > Mathf.Abs(axis.z) ? HalfX : HalfZ;
        public static float HalfAcross(Vector3 axis) => Mathf.Abs(axis.x) > Mathf.Abs(axis.z) ? HalfZ : HalfX;

        public static bool InNet(NetInfo n, Vector3 p)
        {
            Vector3 v = p - n.Mouth;
            float depth = Vector3.Dot(v, n.Out);
            return depth > 0.1f && depth < n.Depth + 0.15f && Mathf.Abs(Vector3.Dot(v, n.Right)) < n.HalfWidth && p.y - IceY < n.Height + 0.2f;
        }

        /// <summary>Within `margin` of the net's frame or mesh, seen from above.</summary>
        public static bool OnFrame(NetInfo n, Vector3 p, float margin)
        {
            float z = Vector3.Dot(p - n.Mouth, n.Out);
            return z > -0.45f - margin && z < n.Back + margin && Mathf.Abs(Vector3.Dot(p - n.Mouth, n.Right)) < n.Side + margin;
        }

        public static NetInfo NetFacing(Vector3 pos, Vector3 forward)
        {
            NetInfo best = null; float bestScore = float.MinValue;
            foreach (var n in Nets)
            {
                Vector3 to = n.Mouth - pos; to.y = 0f;
                float s = Vector3.Dot(forward, to.normalized);
                if (s > bestScore) { bestScore = s; best = n; }
            }
            return best;
        }
    }

    /// <summary>Plain colour materials for the ghosts. Purely visual.</summary>
    internal static class Viz
    {
        static readonly Dictionary<Color, Material> cache = new Dictionary<Color, Material>();

        public static Material Mat(Color c)
        {
            if (cache.TryGetValue(c, out var m) && m) return m;
            Shader s = Shader.Find("Universal Render Pipeline/Unlit");
            if (!s) s = Shader.Find("Universal Render Pipeline/Lit");
            if (!s) s = Shader.Find("Standard");
            if (!s) return null;   // e.g. -nographics: leave the default material
            m = new Material(s) { color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
            if (m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c * 1.2f); }
            cache[c] = m;
            return m;
        }

        /// <summary>Unlit and see-through (alpha from `c`). Only a fallback for the ghost when the game's own ghost material can't be found.</summary>
        public static Material SeeThrough(Color c)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Unlit");
            if (!s) return Mat(c);
            var m = new Material(s) { color = c };
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f); m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }
    }
}
