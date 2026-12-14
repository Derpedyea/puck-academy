// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PuckControl
{
    /// <summary>The course pieces as you see them and as you hit them. Shapes are written in piece coordinates
    /// (x = the way you skate, y = up, z = the skater's right) and turned into Unity's (x = right, z = forward) on the
    /// way into the mesh. Green = go through it, red = stay off it, amber = yours to shoot.</summary>
    internal static class Pieces
    {
        internal static readonly Color Green = C(0x4df273);
        static readonly Color Line = C(0x2bc653), Red = C(0xf2331f), Man = C(0xc8322b), Blue = C(0x5a96ff),
            Dark = C(0x262b31), Amber = C(0xf9b233), Cloth = C(0x2b3038), Skin = C(0xe3b28d);
        static Color C(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);

        /// <summary>One finished shape: what to draw, and the triangles to aim at with the mouse.</summary>
        internal sealed class Shape
        {
            public Mesh Mesh;
            public Material[] Mats;
            public Vector3[] V;
            public int[] T;
            public Bounds Bounds;
        }

        static readonly Dictionary<string, Shape> shapes = new Dictionary<string, Shape>();
        static readonly Dictionary<Color, Material> lit = new Dictionary<Color, Material>(), plain = new Dictionary<Color, Material>();
        static Material curtain, curtainDim, fill, fillNow, off, paint;
        static Texture2D fade, palette;
        static PhysicsMaterial rubber;

        public static void Dispose()
        {
            foreach (var s in shapes.Values) Object.Destroy(s.Mesh);
            foreach (var m in lit.Values.Concat(plain.Values)) if (m) Object.Destroy(m);
            if (curtain) Object.Destroy(curtain);
            if (curtainDim) Object.Destroy(curtainDim);
            if (fill) Object.Destroy(fill);
            if (fillNow) Object.Destroy(fillNow);
            if (off) Object.Destroy(off);
            if (rubber) Object.Destroy(rubber);
            rubber = null;
            Models.Dispose();
            if (fade) Object.Destroy(fade);
            if (paint) Object.Destroy(paint);
            if (palette) Object.Destroy(palette);
            shapes.Clear(); lit.Clear(); plain.Clear();
            curtain = curtainDim = fill = fillNow = off = paint = null; fade = palette = null;
        }

        // ---------- materials ----------

        /// <summary>The colours of the modelled pieces, in the order tools/models/build.py numbers them.</summary>
        static readonly int[] Palette = { 0xf4f4f4, 0xffcc00, 0x175ce6, 0x262b31, 0xf2331f, 0x11ad57, 0xffffff, 0x191d24, 0x424d5d, 0xa3b4c6 };
        const int Colours = 16, Shades = 64;

        /// <summary>One material for every modelled piece: a colour per column, darker toward the bottom, so the shade in
        /// the corners (baked per vertex) costs nothing to draw.</summary>
        static Material Paint()
        {
            if (paint) return paint;
            if (!palette)
            {
                palette = new Texture2D(Colours, Shades, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "PC_palette" };
                for (int x = 0; x < Colours; x++)
                    for (int y = 0; y < Shades; y++)
                    {
                        var c = C(Palette[Mathf.Min(x, Palette.Length - 1)]) * (0.5f + 0.5f * y / (Shades - 1)); c.a = 1f;
                        palette.SetPixel(x, y, c);
                    }
                palette.Apply(false, true);
            }
            var s = Shader.Find("Universal Render Pipeline/Lit");
            paint = s ? new Material(s) : Viz.Mat(Color.white);
            paint.name = "PC_paint";
            paint.mainTexture = palette;
            if (!s) return paint;
            paint.SetTexture("_BaseMap", palette);
            paint.SetFloat("_Smoothness", 0.15f);
            paint.SetFloat("_Metallic", 0f);
            paint.EnableKeyword("_EMISSION");   // see Lit
            paint.SetTexture("_EmissionMap", palette);
            paint.SetColor("_EmissionColor", Color.white * 0.20f);
            return paint;
        }

        static Material Lit(Color c)
        {
            if (lit.TryGetValue(c, out var m) && m) return m;
            var s = Shader.Find("Universal Render Pipeline/Lit");
            if (s)
            {
                m = new Material(s) { color = c, name = "PC_" + ColorUtility.ToHtmlStringRGB(c) };
                m.SetColor("_BaseColor", c);
                m.SetFloat("_Smoothness", 0.15f);
                m.SetFloat("_Metallic", 0f);
                // the arena gives new objects no ambient light: without a glow of their own, sides facing away are black
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", c.linear * 0.35f);
            }
            else m = Viz.Mat(c);
            return lit[c] = m;
        }

        static Material Plain(Color c) => plain.TryGetValue(c, out var m) && m ? m : plain[c] = Viz.Mat(c);

        static Material Curtain(bool bright)
        {
            ref Material m = ref bright ? ref curtain : ref curtainDim;
            if (m) return m;
            m = Viz.SeeThrough(new Color(Green.r, Green.g, Green.b, bright ? 1f : 0.35f));
            if (!m) return null;
            if (!fade)
            {
                fade = new Texture2D(1, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "PC_fade" };
                for (int i = 0; i < 32; i++) fade.SetPixel(0, i, new Color(1f, 1f, 1f, Mathf.Lerp(0.70f, 0.06f, i / 31f)));
                fade.Apply();
            }
            m.mainTexture = fade;
            m.SetTexture("_BaseMap", fade);
            return m;
        }

        static Material Fill() => fill ? fill : fill = Viz.SeeThrough(new Color(Green.r, Green.g, Green.b, 0.2f));
        static Material FillNow() => fillNow ? fillNow : fillNow = Viz.SeeThrough(new Color(Green.r, Green.g, Green.b, 0.45f));

        static Material Off() => off ? off : off = Viz.SeeThrough(new Color(Green.r, Green.g, Green.b, 0f));

        /// <summary>A gate's, loop's or goal's light: 1 = this one now, 0 = out (passed), between = later.</summary>
        public static void Light(MeshRenderer r, string id, float on)
        {
            var m = (Material[])Of(id).Mats.Clone();
            for (int i = 0; i < m.Length; i++)
            {
                if (!m[i]) continue;
                if (m[i] == curtain) m[i] = on >= 1f ? curtain : on > 0f ? Curtain(false) : Off();
                else if (m[i] == fill) m[i] = on >= 1f ? FillNow() : on > 0f ? fill : Off();
            }
            r.sharedMaterials = m;
        }

        // ---------- building shapes ----------

        /// <summary>Collects flat-shaded faces, one submesh per material.</summary>
        sealed class Kit
        {
            readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<Material> mats = new List<Material>();
            readonly List<string> keys = new List<string>();
            readonly List<List<int>> tris = new List<List<int>>();
            Matrix4x4 at = Matrix4x4.identity;

            /// <summary>Piece coordinates to Unity's.</summary>
            static Vector3 U(Vector3 p) => new Vector3(p.z, p.y, p.x);

            public Kit Pose(Vector3 move, Quaternion turn) { at = Matrix4x4.TRS(move, turn, Vector3.one); return this; }
            public Kit Pose() { at = Matrix4x4.identity; return this; }

            List<int> Sub(Material m, string key)
            {
                int i = keys.IndexOf(key);
                if (i < 0) { i = keys.Count; keys.Add(key); mats.Add(m); tris.Add(new List<int>()); }
                return tris[i];
            }

            /// <summary>A flat face (convex, in order) whose front looks along `front`.</summary>
            public void Face(Material m, string key, Vector3 front, params Vector3[] p)
            {
                var t = Sub(m, key);
                int b = v.Count;
                for (int i = 0; i < p.Length; i++) v.Add(U(at.MultiplyPoint3x4(p[i])));
                Vector3 normal = Vector3.zero, want = U(at.MultiplyVector(front));
                for (int i = 1; i + 1 < p.Length; i++) normal += Vector3.Cross(v[b + i] - v[b], v[b + i + 1] - v[b]);
                normal.Normalize();
                bool turn = Vector3.Dot(normal, want) < 0f;
                for (int i = 0; i < p.Length; i++)
                {
                    n.Add(turn ? -normal : normal);
                    uv.Add(new Vector2(p.Length == 4 && (i == 1 || i == 2) ? 1f : 0f, p.Length == 4 && i >= 2 ? 1f : 0f));
                }
                for (int i = 1; i + 1 < p.Length; i++) { t.Add(b); t.Add(b + (turn ? i + 1 : i)); t.Add(b + (turn ? i : i + 1)); }
            }

            /// <summary>Seen from both sides.</summary>
            public void Sheet(Material m, string key, Vector3 front, params Vector3[] p) { Face(m, key, front, p); Face(m, key, -front, p); }

            /// <summary>Flat on the ground, `y` up.</summary>
            public void Floor(Color c, float y, params Vector2[] p) =>
                Face(Plain(c), "p" + c, Vector3.up, p.Select(q => new Vector3(q.x, y, q.y)).ToArray());

            public void Box(Color c, float l, float h, float w, float x, float y, float z)
            {
                Vector3 a = new Vector3(x - l / 2f, y - h / 2f, z - w / 2f), b = new Vector3(x + l / 2f, y + h / 2f, z + w / 2f);
                Prism(c, a.z, b.z, new Vector2(a.x, a.y), new Vector2(b.x, a.y), new Vector2(b.x, b.y), new Vector2(a.x, b.y));
            }

            /// <summary>A convex outline in x, y pulled along z.</summary>
            public void Prism(Color c, float z0, float z1, params Vector2[] p)
            {
                var m = Lit(c); string key = "l" + c;
                Vector2 mid = Vector2.zero; foreach (var q in p) mid += q / p.Length;
                Face(m, key, Vector3.back, p.Select(q => new Vector3(q.x, q.y, z0)).ToArray());
                Face(m, key, Vector3.forward, p.Select(q => new Vector3(q.x, q.y, z1)).ToArray());
                for (int i = 0; i < p.Length; i++)
                {
                    Vector2 a = p[i], b = p[(i + 1) % p.Length];
                    if ((b - a).sqrMagnitude < 1e-6f) continue;
                    Vector2 o = new Vector2(b.y - a.y, a.x - b.x);
                    if (Vector2.Dot(o, (a + b) / 2f - mid) < 0f) o = -o;
                    Face(m, key, new Vector3(o.x, o.y, 0f), new Vector3(a.x, a.y, z0), new Vector3(b.x, b.y, z0), new Vector3(b.x, b.y, z1), new Vector3(a.x, a.y, z1));
                }
            }

            /// <summary>A cone, tube or (with radii per ring) a ball: rings of `sides` points up the y axis.</summary>
            public void Lathe(Color c, int sides, float x, float z, params Vector2[] rings)
            {
                var m = Lit(c); string key = "l" + c;
                Vector3 P(Vector2 r, int s) { float a = s * 2f * Mathf.PI / sides; return new Vector3(x + r.x * Mathf.Cos(a), r.y, z + r.x * Mathf.Sin(a)); }
                for (int s = 0; s < sides; s++)
                {
                    float a = (s + 0.5f) * 2f * Mathf.PI / sides;
                    var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    for (int i = 0; i + 1 < rings.Length; i++)
                    {
                        Vector2 lo = rings[i], hi = rings[i + 1];
                        Vector3 front = o * (hi.y - lo.y) + Vector3.up * (lo.x - hi.x);
                        if (hi.x < 1e-3f) Face(m, key, front, P(lo, s), P(lo, s + 1), new Vector3(x, hi.y, z));
                        else if (lo.x < 1e-3f) Face(m, key, front, new Vector3(x, lo.y, z), P(hi, s + 1), P(hi, s));
                        else Face(m, key, front, P(lo, s), P(lo, s + 1), P(hi, s + 1), P(hi, s));
                    }
                }
                var top = rings[rings.Length - 1];
                if (top.x > 1e-3f) Face(m, key, Vector3.up, Enumerable.Range(0, sides).Select(s => P(top, s)).ToArray());
            }

            /// <summary>A piece from assets/pieces/models.bin (made by tools/models/build.py, which explains the format).
            /// It is in Unity's coordinates already.</summary>
            public void Model(string id)
            {
                using (var s = typeof(Pieces).Assembly.GetManifestResourceStream("pieces/models.bin"))
                {
                    if (s == null) { Debug.LogError("[PuckControl] The piece models are missing from the mod"); return; }
                    var r = new BinaryReader(s);
                    r.ReadInt32();   // "PCM1"
                    for (int left = r.ReadUInt16(); left > 0; left--)
                    {
                        string name = r.ReadString();   // a length byte, then the name
                        int verts = r.ReadUInt16(), faces = r.ReadUInt16();
                        if (name != id) { s.Seek(verts * 11 + faces * 6, SeekOrigin.Current); continue; }
                        var t = Sub(Paint(), "paint");
                        int b = v.Count;
                        for (int i = 0; i < verts; i++)
                        {
                            v.Add(new Vector3(r.ReadInt16(), r.ReadInt16(), r.ReadInt16()) / 1000f);
                            n.Add(new Vector3(r.ReadSByte(), r.ReadSByte(), r.ReadSByte()).normalized);
                            uv.Add(new Vector2((r.ReadByte() + 0.5f) / Colours, (0.5f + r.ReadByte() / 255f * (Shades - 1)) / Shades));
                        }
                        for (int i = 0; i < faces * 3; i++) t.Add(b + r.ReadUInt16());
                        return;
                    }
                }
                Debug.LogError("[PuckControl] No model for piece " + id);
            }

            public void Ring(Color c, float y, float r0, float r1, float from = 0f, float to = 360f)
            {
                int n = Mathf.CeilToInt((to - from) / 8f);
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = Round(Mathf.Lerp(from, to, i / (float)n)), b = Round(Mathf.Lerp(from, to, (i + 1f) / n));
                    if (r0 <= 0f) Floor(c, y, Vector2.zero, a * r1, b * r1);
                    else Floor(c, y, a * r0, a * r1, b * r1, b * r0);
                }
            }

            public static Vector2 Round(float deg) => new Vector2(Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad));

            public Shape Done(string name)
            {
                var mesh = new Mesh { name = "PC_" + name };
                if (v.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv);
                mesh.subMeshCount = tris.Count;
                for (int i = 0; i < tris.Count; i++) mesh.SetTriangles(tris[i], i);
                mesh.RecalculateBounds();
                return new Shape { Mesh = mesh, Mats = mats.ToArray(), V = v.ToArray(), T = tris.SelectMany(t => t).ToArray(), Bounds = mesh.bounds };
            }
        }

        public static Shape Of(string id)
        {
            if (shapes.TryGetValue(id, out var s) && s.Mesh) return s;
            var k = new Kit();
            Draw(k, id);
            return shapes[id] = k.Done(id);
        }

        static void Draw(Kit k, string id)
        {
            switch (id)
            {
                case "mate":
                    k.Ring(Blue, 0.04f, 0.46f, 0.62f);
                    var centre = V2(CourseRules.BladeOffset, 0);
                    for (int n = 0; n < 32; n++)
                    {
                        var a = Kit.Round(n * 11.25f);
                        var b = Kit.Round((n + 1) * 11.25f);
                        var u = centre + a * CourseRules.CatchRadius;
                        var v = centre + b * CourseRules.CatchRadius;
                        k.Floor(Line, 0.04f, u, u + a * 0.13f, v + b * 0.13f, v);
                        k.Face(Fill(), "fill", Vector3.up, V3(centre.x, .035f, 0), V3(u.x, .035f, u.y), V3(v.x, .035f, v.y));
                    }
                    break;
                case "start":
                    k.Ring(Blue, 0.04f, 0.8f, 1.05f);
                    k.Floor(Blue, 0.05f, V2(1.2f, -0.28f), V2(2.3f, -0.28f), V2(2.3f, 0.28f), V2(1.2f, 0.28f));
                    k.Floor(Blue, 0.05f, V2(2.3f, -0.75f), V2(3.3f, 0f), V2(2.3f, 0.75f));
                    break;
                case "skater": Skater(k, Blue); break;
                case "man": k.Pose(Vector3.zero, Quaternion.Euler(0f, 180f, 0f)); Skater(k, Man); break;
                case "gate": Gate(k, id, 4.5f); break;
                case "gatew": Gate(k, id, 8f); break;
                case "loopl": Loop(k, 1); break;
                case "loopr": Loop(k, -1); break;
                case "cone":
                    k.Box(Dark, 0.40f, 0.04f, 0.40f, 0f, 0.02f, 0f);
                    k.Lathe(Red, 14, 0f, 0f, V2(0.12f, 0.04f), V2(0.055f, 0.43f));
                    break;
                case "finish": Finish(k); break;
                case "puck":
                    k.Lathe(Dark, 24, 0f, 0f, V2(0.15f, 0f), V2(0.15f, 0.1f));
                    goto case "puck-ring";
                case "puck-ring":
                    k.Ring(Amber, 0.04f, 0.34f, 0.45f);
                    break;
                case "goal":
                    k.Sheet(Curtain(true), "curtain", Vector3.right, V3(0f, 0f, -1.75f), V3(0f, 0f, 1.75f), V3(0f, 1.7f, 1.75f), V3(0f, 1.7f, -1.75f));
                    break;
                case "passer":   // pick the machine behind the puck, also used if the prefab is unavailable
                    k.Box(Dark, 1.32f, 1f, 1f, -0.74f, 0.5f, 0f);
                    break;
                case "deke": case "tire": case "rebound":
                case "wall": case "wallw": case "low": case "curve": case "slot": k.Model(id); break;
                default: Debug.LogError("[PuckControl] No shape for piece " + id); break;
            }
        }

        static Vector2 V2(float x, float y) => new Vector2(x, y);
        static Vector3 V3(float x, float y, float z) => new Vector3(x, y, z);

        static void Gate(Kit k, string id, float w)
        {
            float h = w / 2f;
            k.Model(id);
            k.Floor(Line, 0.035f, V2(-0.08f, -h), V2(0.08f, -h), V2(0.08f, h), V2(-0.08f, h));
            k.Sheet(Curtain(true), "curtain", Vector3.right, V3(0f, 0.02f, -h), V3(0f, 0.02f, h), V3(0f, 1.92f, h), V3(0f, 1.92f, -h));
        }

        /// <summary>The ring you skate round the cone, with an arrow for which way (dir 1 = left). The cone itself is its
        /// own object, so it can fall over.</summary>
        static void Loop(Kit k, int dir)
        {
            k.Ring(Line, 0.045f, 1.75f, 2.02f, 200f, 520f);
            for (int i = 0; i < 40; i++)
            {
                Vector2 a = Kit.Round(i * 9f) * 1.75f, b = Kit.Round(i * 9f + 9f) * 1.75f;
                k.Face(Fill(), "fill", Vector3.up, V3(0f, 0.035f, 0f), V3(a.x, 0.035f, a.y), V3(b.x, 0.035f, b.y));
            }
            // you come in from behind (-x) and pass the cone on the side you turn toward: the gap in the ring is there
            float at = dir > 0 ? 200f : 160f;
            Vector2 c = Kit.Round(at) * 1.885f, on = new Vector2(Mathf.Sin(at * Mathf.Deg2Rad), -Mathf.Cos(at * Mathf.Deg2Rad)) * dir, side = new Vector2(-on.y, on.x);
            k.Floor(Line, 0.05f, c - side * 0.5f, c + side * 0.5f, c + on * 0.8f);
        }

        static void Finish(Kit k)
        {
            k.Model("finish");
            for (int r = 0; r < 2; r++)
                for (int i = 0; i < 10; i++)
                {
                    float z = -2.5f + i * 0.5f, x = -0.5f + r * 0.5f;
                    k.Floor((i + r) % 2 == 0 ? Color.white : Dark, 0.04f, V2(x, z), V2(x + 0.5f, z), V2(x + 0.5f, z + 0.5f), V2(x, z + 0.5f));
                }
        }

        static void Skater(Kit k, Color c)
        {
            foreach (int s in new[] { -1, 1 })
            {
                k.Box(Dark, 0.34f, 0.12f, 0.13f, 0.02f, 0.06f, s * 0.17f);
                k.Box(Cloth, 0.24f, 0.62f, 0.22f, 0f, 0.42f, s * 0.17f);
                k.Box(c, 0.3f, 0.46f, 0.2f, 0.12f, 1.16f, s * 0.44f);
            }
            k.Box(Cloth, 0.4f, 0.28f, 0.62f, 0f, 0.78f, 0f);
            k.Box(c, 0.42f, 0.62f, 0.74f, 0f, 1.18f, 0f);
            Vector2[] Ball(float r, float y, float from) => Enumerable.Range(0, 7).Select(i =>
                { float a = Mathf.Lerp(from, 90f, i / 6f) * Mathf.Deg2Rad; return V2(i == 6 ? 0f : r * Mathf.Cos(a), y + r * Mathf.Sin(a)); }).ToArray();
            k.Lathe(Skin, 12, 0.03f, 0f, Ball(0.19f, 1.64f, -60f));
            k.Lathe(c, 12, 0f, 0f, Ball(0.225f, 1.67f, -8f));
            k.Pose(V3(0.88f, 0.58f, 0.32f), Quaternion.Euler(0f, 0f, -41f));
            if (c == Blue) k.Box(Dark, 1.5f, 0.05f, 0.04f, 0f, 0f, 0f);
            k.Pose();
            if (c == Blue) k.Box(Dark, 0.1f, 0.1f, 0.34f, 1.42f, 0.06f, 0.22f);
        }

        // ---------- objects ----------

        static GameObject Show(Shape s, string name, Transform parent, bool ok = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = s.Mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = ok ? s.Mats : s.Mats.Select(_ => Lit(NotOk)).ToArray();
            return go;
        }

        public static Vector3 Local(float x, float y, float z) => new Vector3(z, y, x);

        static readonly Color NotOk = new Color32(0xff, 0x3b, 0x30, 255);

        /// <summary>The game's own model where there is one, ours where there isn't.</summary>
        static void Real(string id, string name, Transform parent, bool ok)
        {
            if (!Models.Get(id, name, parent, ok ? null : Lit(NotOk))) Show(Of(id), name, parent, ok);
        }

        /// <summary>One piece, standing where it belongs under a course root. ok = false draws it all red.</summary>
        public static GameObject Build(Item i, Transform parent, bool ok = true, bool skater = true)
        {
            var go = new GameObject(i.K);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Local(i.X, 0f, i.Z);
            go.transform.localRotation = Quaternion.Euler(0f, i.R, 0f);
            if (i.Length > 0f) go.transform.localScale = new Vector3(i.Stretch, 1f, 1f);
            if (i.K == "cone" || i.K == "man") Real(i.K, "shape", go.transform, ok);
            else if (i.K == "puck" && Models.Get("puck", "puck", go.transform, ok ? null : Lit(NotOk)))
                Show(Of("puck-ring"), "shape", go.transform, ok);
            else Show(Of(i.K), "shape", go.transform, ok);
            if (i.Kind.Loop != 0) Real("cone", "cone", go.transform, ok);
            if (i.K == "start" && skater || i.K == "mate") Real("skater", "skater", go.transform, ok);
            if (i.K == "puck" && i.V > 0f)
            {
                Real("passer", "passer", go.transform, ok);
                Arrow(i, go.transform, ok);
            }
            if (i.Ai != 0 && skater) Plans(i, go.transform, ok);
            return go;
        }

        public static void Put(Transform t, Item i) => t.SetLocalPositionAndRotation(Local(i.X, 0f, i.Z), Quaternion.Euler(0f, i.R, 0f));

        /// <summary>On the ice by a defender who moves: side to side, a bar they hold in front of the net, or after the puck.</summary>
        static void Plans(Item i, Transform parent, bool ok)
        {
            const float y = 0.045f;
            var k = new Kit();
            void Head(Vector2 tip, Vector2 d)
            {
                Vector2 n = new Vector2(-d.y, d.x) * 0.38f, b = tip - d * 0.75f;
                k.Floor(Red, y, b - n, tip, b + n);
            }
            if (i.Ai == Minds.Patrol)
                foreach (int s in new[] { -1, 1 })
                {
                    float a = s * 0.75f, b = s * (i.Reach - 0.75f);
                    if (i.Reach > 1.5f) k.Floor(Red, y, V2(-0.11f, a), V2(0.11f, a), V2(0.11f, b), V2(-0.11f, b));
                    Head(V2(0f, s * i.Reach), V2(0f, s));
                }
            else if (i.Ai == Minds.Block)
                k.Floor(Red, y, V2(-1.3f, -1.4f), V2(-1.05f, -1.4f), V2(-1.05f, 1.4f), V2(-1.3f, 1.4f));
            else
            {
                k.Floor(Red, y, V2(-0.9f, -0.11f), V2(-2.1f, -0.11f), V2(-2.1f, 0.11f), V2(-0.9f, 0.11f));
                Head(V2(-2.8f, 0f), V2(-1f, 0f));
            }
            var shape = k.Done("plans");
            Show(shape, "plans", parent, ok).AddComponent<OwnMesh>().Mesh = shape.Mesh;
        }

        // Only the machine stays in place. The moving puck is a network object.
        public static void Passer(Item i, Transform parent)
        {
            var mount = new GameObject("feed").transform;
            mount.SetParent(parent, false);
            Put(mount, i);
            Real("passer", "passer", mount, true);
        }

        // A direction guide, not a prediction of friction, bounces or interceptions.
        public static void PassLine(PackShot shot, Transform parent)
        {
            var p = shot.Puck;
            if (p == null || p.V <= 0f || shot.Start == null) return;
            var target = shot.Blade;
            var origin = V2(p.X, p.Z);
            var dir = CourseRules.ToWorld(p, 1f, 0f) - origin;
            var side = V2(-dir.y, dir.x) * 0.085f;
            var k = new Kit();
            const float y = 0.055f;
            float distance = Vector2.Distance(target, origin);
            for (float a = ArrowLength(p) + 0.35f; a < distance; a += 1.05f)
            {
                Vector2 from = origin + dir * a, to = origin + dir * Mathf.Min(a + 0.6f, distance);
                if ((CourseRules.Within(to, 0.1f) - to).sqrMagnitude > 0.001f) break;
                k.Floor(Amber, y, from - side, to - side, to + side, from + side);
            }
            for (int n = 0; n < 24; n++)
            {
                Vector2 At(int i) => V2(Mathf.Cos(i * Mathf.PI / 12), Mathf.Sin(i * Mathf.PI / 12));
                var a = At(n); var b = At(n + 1);
                k.Floor(Amber, y, target + a * 0.38f, target + b * 0.38f, target + b * 0.54f, target + a * 0.54f);
            }
            var s = k.Done("pass");
            Show(s, "pass", parent).AddComponent<OwnMesh>().Mesh = s.Mesh;
        }

        static float ArrowLength(Item i) => 1.7f + i.V * 0.25f;

        /// <summary>Which way the puck is sent, longer for a faster one.</summary>
        static void Arrow(Item i, Transform parent, bool ok)
        {
            var k = new Kit();
            float tip = ArrowLength(i), neck = tip - 0.75f;
            k.Floor(Amber, 0.045f, V2(0.75f, -0.11f), V2(neck, -0.11f), V2(neck, 0.11f), V2(0.75f, 0.11f));
            k.Floor(Amber, 0.045f, V2(neck, -0.38f), V2(tip, 0f), V2(neck, 0.38f));
            var s = k.Done("arrow");
            Show(s, "arrow", parent, ok).AddComponent<OwnMesh>().Mesh = s.Mesh;
        }

        /// <summary>An empty object with the course's own axes: put pieces under it.</summary>
        public static Transform Root(string name, Frame f)
        {
            var t = new GameObject(name).transform;
            t.SetPositionAndRotation(new Vector3(f.O.x, Rink.IceY, f.O.z), Quaternion.LookRotation(f.F, Vector3.up));
            return t;
        }

        /// <summary>Dashes along the line you skate.</summary>
        public static void Dashes(CourseRoute r, Transform parent)
        {
            if (r == null) return;
            var k = new Kit();
            var c = new Color32(0x2b, 0x4a, 0x73, 255);
            for (int i = 0; i + 3 < r.Points.Count; i += 6)
            {
                Vector3 a = r.Points[i], b = r.Points[i + 3], d = b - a;
                if (d.sqrMagnitude < 0.01f) continue;
                Vector3 side = Vector3.Cross(Vector3.up, Pack.Flat(d)).normalized * 0.085f, up = Vector3.up * 0.06f;
                k.Face(Plain(c), "p", Vector3.up, a - side + up, a + side + up, b + side + up, b - side + up);
            }
            var s = k.Done("route");
            if (s.V.Length > 0) Show(s, "route", parent).AddComponent<OwnMesh>().Mesh = s.Mesh;
            else Object.Destroy(s.Mesh);
        }

        /// <summary>A bright frame round a piece's footprint: picked, or about to be placed.</summary>
        public static GameObject Outline(Item i, Transform parent, bool ok)
        {
            float a = i.Kind.L / 2f + 0.25f, b = i.Width / 2f + 0.25f;
            var c = ok ? new Color32(0x1f, 0x7b, 0xff, 255) : new Color32(0xff, 0x3b, 0x30, 255);
            var k = new Kit();
            foreach (int s in new[] { -1, 1 })
            {
                k.Floor(c, 0.07f, V2(-a, s * b), V2(a, s * b), V2(a, s * (b - 0.2f)), V2(-a, s * (b - 0.2f)));
                k.Floor(c, 0.07f, V2(s * a, -b), V2(s * a, b), V2(s * (a - 0.2f), b), V2(s * (a - 0.2f), -b));
            }
            var shape = k.Done("outline");
            var go = Show(shape, "outline", parent);
            go.AddComponent<OwnMesh>().Mesh = shape.Mesh;
            Put(go.transform, i);
            return go;
        }

        // ---------- aiming ----------

        /// <summary>The piece a ray hits first. The ray is in the course root's own space.</summary>
        public static Item Hit(Ray ray, List<Item> items, System.Func<Item, bool> want)
        {
            Item best = null; float near = float.MaxValue;
            foreach (var i in items)
            {
                if (!want(i)) continue;
                Vector3 pos = Local(i.X, 0f, i.Z);
                var back = Quaternion.Euler(0f, -i.R, 0f);
                // Intersect the unscaled mesh and compare distances in the course space.
                var origin = back * (ray.origin - pos);
                var dir = back * ray.direction;
                origin.x /= i.Stretch; dir.x /= i.Stretch;
                float scale = dir.magnitude;
                var r = new Ray(origin, dir);
                for (int part = 0; part < 2; part++)
                {
                    string id = part == 0 ? i.K : i.Kind.Loop != 0 ? "cone" : i.K is "start" or "mate" ? "skater" : i.V > 0f ? "passer" : null;
                    if (id == null) break;
                    var s = Of(id);
                    var bounds = s.Bounds; bounds.Expand(0.02f);
                    if (!bounds.IntersectRay(r, out float enter) || enter > near * scale) continue;
                    // Clicking the ice in the bore should select the tire too.
                    if (id == "tire" && Mathf.Abs(r.direction.y) > 1e-5f)
                    {
                        float ice = -r.origin.y / r.direction.y;
                        if (ice > 0 && ice < near * scale && r.GetPoint(ice).sqrMagnitude <= 0.32f * 0.32f)
                        { near = ice / scale; best = i; }
                    }
                    for (int t = 0; t < s.T.Length; t += 3)
                    {
                        Vector3 a = s.V[s.T[t]], e1 = s.V[s.T[t + 1]] - a, e2 = s.V[s.T[t + 2]] - a, h = Vector3.Cross(r.direction, e2);
                        float det = Vector3.Dot(e1, h);
                        if (Mathf.Abs(det) < 1e-7f) continue;
                        Vector3 o = r.origin - a;
                        float u = Vector3.Dot(o, h) / det;
                        if (u < 0f || u > 1f) continue;
                        Vector3 q = Vector3.Cross(o, e1);
                        float v = Vector3.Dot(r.direction, q) / det;
                        if (v < 0f || u + v > 1f) continue;
                        float d = Vector3.Dot(e2, q) / (det * scale);
                        if (d <= 0f || d >= near) continue;
                        near = d; best = i;
                    }
                }
            }
            return best;
        }

        // ---------- what you bump into (server side) ----------

        const int ArcCuts = 12;

        /// <summary>Solid copies of the course on the ice's own layer and with the ice's own material, so a puck comes
        /// off them the way it does off the ice. Null (with a log line) if the ice can't be found.</summary>
        public static GameObject Solid(List<Item> items, Frame f)
        {
            int layer = LayerMask.NameToLayer("Ice");
            if (layer < 0 || !Physics.Raycast(Rink.Center + Vector3.up * 5f, Vector3.down, out var ice, 20f, 1 << layer))
            {
                Debug.LogError("[PuckControl] No ice found to copy: the course can't be built"); return null;
            }
            var material = ice.collider.sharedMaterial;
            var root = Root("PuckControl_CourseSolid", f);
            foreach (var i in items)
            {
                var go = new GameObject(i.K) { layer = layer };
                go.transform.SetParent(root, false);
                go.transform.localPosition = Local(i.X, 0f, i.Z);
                go.transform.localRotation = Quaternion.Euler(0f, i.R, 0f);

                void Box(float l, float h, float w, float x, float y, float z)
                {
                    var b = go.AddComponent<BoxCollider>();
                    b.center = Local(x, y, z); b.size = Local(l, h, w); b.sharedMaterial = material;
                }

                switch (i.K)
                {
                    case "deke":
                        Box(0.14f, 0.12f, 2.06f, 0f, 0.345f, 0f);
                        foreach (int side in new[] { -1, 1 }) Box(i.Kind.L, 0.46f, 0.34f, 0f, 0.23f, side * 1.03f);
                        break;
                    case "rebound":
                        if (!rubber) rubber = new PhysicsMaterial("PC_Rebound")
                        {
                            bounciness = 0.85f, bounceCombine = PhysicsMaterialCombine.Maximum,
                            dynamicFriction = 0f, staticFriction = 0f, frictionCombine = PhysicsMaterialCombine.Minimum
                        };
                        var pad = go.AddComponent<BoxCollider>();
                        pad.size = Local(i.Kind.L, 0.31f, i.Width); pad.center = Vector3.up * 0.155f;
                        pad.sharedMaterial = rubber;
                        Box(0.09f, 0.19f, 0.67f, 0f, 0.405f, 0f);   // handle
                        break;
                    case "tire":
                        // Short overlapping tread sections leave the bore open. No mesh cooking at load time.
                        for (int n = 0; n < ArcCuts; n++)
                        {
                            var tread = new GameObject("tread") { layer = layer };
                            tread.transform.SetParent(go.transform, false);
                            var turn = Quaternion.Euler(0f, n * 360f / ArcCuts, 0f);
                            tread.transform.SetLocalPositionAndRotation(turn * Local(0.46f, 0.16f, 0f), turn);
                            var b = tread.AddComponent<BoxCollider>();
                            b.size = Local(0.34f, 0.32f, 0.34f); b.sharedMaterial = material;
                        }
                        break;
                    case "wall": case "wallw": Box(0.26f, 2f, i.Width, 0f, 1f, 0f); break;
                    case "low": Box(0.26f, 1f, i.Width, 0f, 0.5f, 0f); break;
                    case "slot":
                        Box(0.26f, 0.9f, i.Width, 0f, 0.75f, 0f);
                        foreach (int s in new[] { -1, 1 }) Box(0.5f, 0.34f, 0.16f * i.Stretch, 0f, 0.17f, s * 1.42f * i.Stretch);
                        break;
                    case "curve":
                        for (int n = 0; n < ArcCuts; n++)
                        {
                            float deg = -90f * (n + 0.5f) / ArcCuts; var d = Kit.Round(deg);
                            var seg = new GameObject("arc") { layer = layer };
                            seg.transform.SetParent(go.transform, false);
                            seg.transform.localPosition = Local(-1.5f + 2.89f * d.x, 1f, 1.5f + 2.89f * d.y);
                            seg.transform.localRotation = Quaternion.Euler(0f, deg, 0f);
                            var b = seg.AddComponent<BoxCollider>();
                            b.size = Local(0.26f, 2f, 0.42f); b.sharedMaterial = material;
                        }
                        break;
                    case "mate": case "man":
                        var cap = go.AddComponent<CapsuleCollider>();
                        // Carry the full radius down to the ice. A rounded foot pushes fast pucks under it.
                        cap.radius = 0.42f; cap.height = 1.9f + cap.radius;
                        cap.center = Vector3.up * ((1.9f - cap.radius) / 2f);
                        cap.sharedMaterial = material;
                        break;
                }
            }
            Physics.SyncTransforms();
            return root.gameObject;
        }
    }

    /// <summary>Frees a one-off mesh together with the object that shows it.</summary>
    internal sealed class OwnMesh : MonoBehaviour
    {
        public Mesh Mesh;
        void OnDestroy() { if (Mesh) Destroy(Mesh); }
    }
}
