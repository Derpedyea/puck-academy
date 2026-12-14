// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PuckControl
{
    /// <summary>Your best run of a drill, kept so you can race it: body, stick and puck poses over time, in the
    /// drill's own frame (so it replays toward either net), plus the time you passed each gate.</summary>
    internal sealed class GhostRun
    {
        public const int Stride = 18;   // t, body pos + rot, stick pos + rot, puck pos
        public float Time;
        public List<float> Splits = new List<float>();
        public float[] S;
        public int Count => S == null ? 0 : S.Length / Stride;
    }

    /// <summary>One ghost per drill, in PuckControl_ghosts.json next to the records.</summary>
    internal static class Ghosts
    {
        static Dictionary<string, GhostRun> all;
        static string Path => System.IO.Path.Combine(System.IO.Path.GetFullPath("."), "PuckControl_ghosts.json");

        static Dictionary<string, GhostRun> All => all ??= Store.Read(Path, new Dictionary<string, GhostRun>());

        public static GhostRun Get(string id) => All.TryGetValue(id, out var g) && g != null && g.Count >= 2 ? g : null;
        public static void Set(string id, GhostRun g) { All[id] = g; Store.Write(Path, All, indent: false); }
        public static void Forget(string id) { if (All.Remove(id)) Store.Write(Path, All, indent: false); }
        public static void Clear() { All.Clear(); Store.Write(Path, All, indent: false); }
    }

    /// <summary>Converts world poses to the drill frame and back: origin at centre ice, z toward the target net.</summary>
    internal readonly struct GhostSpace
    {
        readonly Vector3 o; readonly Quaternion q, inv;
        public GhostSpace(Frame f) { o = f.O; q = Quaternion.LookRotation(f.F, Vector3.up); inv = Quaternion.Inverse(q); }
        public Vector3 Local(Vector3 p) => inv * (p - o);
        public Quaternion Local(Quaternion r) => inv * r;
        public Vector3 World(Vector3 p) => o + q * p;
        public Quaternion World(Quaternion r) => q * r;
    }

    /// <summary>Samples a rep at 15 Hz while it runs.</summary>
    internal sealed class GhostRecorder
    {
        const float Rate = 1f / 15f;
        readonly GhostSpace space;
        readonly List<float> s = new List<float>(1024);
        readonly List<float> splits = new List<float>();
        float next;

        public GhostRecorder(Frame f) { space = new GhostSpace(f); }

        public void Tick(float t, Player p, Puck puck, bool force = false)
        {
            if (!force && t < next) return;
            next = t + Rate;
            var body = GhostView.BodySource(p); var stick = GhostView.StickSource(p);
            if (!body || !stick || !puck) return;
            if (!Finite(body.position) || !Finite(stick.position) || !Finite(puck.transform.position)) return;   // exploded physics
            s.Add(R(t));
            Add(space.Local(body.position)); Add(space.Local(body.rotation));
            Add(space.Local(stick.position)); Add(space.Local(stick.rotation));
            Add(space.Local(puck.transform.position));
        }

        public void Split(float t) => splits.Add(R(t));

        public GhostRun Finish(float time) => new GhostRun { Time = R(time), Splits = new List<float>(splits), S = s.ToArray() };

        static bool Finite(Vector3 v) => !float.IsNaN(v.x + v.y + v.z) && !float.IsInfinity(v.x + v.y + v.z);
        void Add(Vector3 v) { s.Add(R(v.x)); s.Add(R(v.y)); s.Add(R(v.z)); }
        void Add(Quaternion r) { s.Add(R(r.x)); s.Add(R(r.y)); s.Add(R(r.z)); s.Add(R(r.w)); }
        static float R(float v) => Mathf.Round(v * 1000f) / 1000f;   // mm and ms: keeps the file small
    }

    /// <summary>The ghost on the ice: a frozen copy of your skater and stick drawn with Puck's own crease-ghost
    /// material (the see-through look the game uses for players in the goalie's crease), moved along a GhostRun.
    /// Its puck is a cyan see-through disc instead, so it never passes for your real (black) puck. The skater and
    /// stick and puck fade out as they come near your camera, so you never look at your own puck through them.</summary>
    internal sealed class GhostView
    {
        /// <summary>Held at the finish this long after its time, then hidden.</summary>
        const float Linger = 1.2f;
        const float NearAlpha = 0.12f, FarAlpha = 0.4f;
        /// <summary>Flat distance from your camera to the ghost skater: fully shown beyond ShowAt, gone inside HideAt.</summary>
        const float HideAt = 1.5f, ShowAt = 4f;
        /// <summary>Cyan like the H example puck, a little stronger so it shows on white ice.</summary>
        static readonly Color PuckColor = new Color(0.3f, 0.8f, 1f, 0.75f);
        static readonly System.Reflection.FieldInfo GhostMaterialField = AccessTools.Field(typeof(MeshGhoster), "ghostMaterial");

        public GhostRun Run;
        readonly GameObject root;
        readonly Transform body, stick, puck;
        readonly List<Mesh> baked = new List<Mesh>();
        readonly Material puckMat;
        readonly List<Material> fadeMats = new List<Material>();   // the skater's and stick's ghost materials
        readonly List<Renderer> fadeParts = new List<Renderer>();
        /// <summary>Set for a shot's demo: the stick and puck are what you watch, so only the skater fades near you.</summary>
        readonly bool demo;
        readonly TrailRenderer trail;
        const float DemoStickAlpha = 0.85f, DemoBodyAlpha = 0.6f;
        static readonly Color DemoColor = new Color(0.1f, 0.55f, 0.95f, 1f);
        float fade = -1f;
        bool partsOn = true;

        public bool Visible => root && root.activeSelf;
        public Vector3 BodyPosition => body ? body.position : Vector3.zero;
        public Vector3 PuckPosition => puck ? puck.position : Vector3.zero;
        /// <summary>How much of the skater and stick shows: 1 = all, 0 = hidden because it's on top of you.</summary>
        public float Fade => fade;
        public string EyeSource { get; private set; } = "none";
        /// <summary>Renderers copied for the skater (0 = the game's player prefab changed and the ghost is invisible).</summary>
        public int BodyParts => body ? body.GetComponentsInChildren<MeshRenderer>(true).Length : 0;

        internal static Transform BodySource(Player p) => p && p.PlayerBody ? (p.PlayerBody.PlayerMesh ? p.PlayerBody.PlayerMesh.transform : p.PlayerBody.transform) : null;
        internal static Transform StickSource(Player p) => p && p.Stick ? (p.Stick.StickMesh ? p.Stick.StickMesh.transform : p.Stick.transform) : null;

        public GhostView(Player p, Component puckSource, GhostRun run, bool demo = false)
        {
            Run = run; this.demo = demo;
            root = new GameObject("PuckControl_Ghost");
            Material ghostMat = null;
            var g = p.PlayerBody.PlayerMesh ? p.PlayerBody.PlayerMesh.GetComponent<MeshGhoster>() : null;
            if (g && GhostMaterialField != null) ghostMat = GhostMaterialField.GetValue(g) as Material;
            if (!ghostMat) Debug.LogWarning("[PuckControl] No game ghost material found; using a plain see-through one");
            else Debug.Log($"[PuckControl] ghost material {ghostMat.shader.name}: fade {F(ghostMat, "_FadeNear")}-{F(ghostMat, "_FadeFar")} m, alpha {F(ghostMat, "_NearAlpha")}-{F(ghostMat, "_FarAlpha")}, camera fade {F(ghostMat, "_CameraFade")}");
            body = Copy(BodySource(p), "body", ghostMat);
            stick = Copy(StickSource(p), "stick", ghostMat);
            puckMat = Viz.SeeThrough(PuckColor);
            puck = Copy(puckSource ? puckSource.transform : null, "puck", null, puckMat);
            if (demo)
            {
                trail = puck.gameObject.AddComponent<TrailRenderer>();
                trail.sharedMaterial = puckMat;
                trail.time = 0.4f; trail.minVertexDistance = 0.05f; trail.numCapVertices = 4;
                trail.widthCurve = AnimationCurve.Linear(0f, 0.22f, 1f, 0f);
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            root.SetActive(false);
        }

        /// <summary>Renderers only (no physics, scripts or network parts), posed as they are right now, so the copy
        /// can't push anything around. Renderers the game hides for your own first-person view are switched on.</summary>
        Transform Copy(Transform src, string name, Material ghostMat, Material solid = null)
        {
            var dst = new GameObject("PC_Ghost_" + name).transform;
            dst.SetParent(root.transform, false);
            if (!src) return dst;
            foreach (var r in src.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.gameObject.activeInHierarchy || r.sharedMaterial == null || r.sharedMaterial.shader == null) continue;
                if (r.sharedMaterial.shader.name.StartsWith("TextMeshPro")) continue;   // name/number text
                if (solid && r.sharedMaterial.shader.name.Contains("Shadow")) continue;   // the puck's 10 m height-shadow plane
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer sk) { mesh = new Mesh(); sk.BakeMesh(mesh); baked.Add(mesh); }
                else if (r is MeshRenderer) { var mf = r.GetComponent<MeshFilter>(); mesh = mf ? mf.sharedMesh : null; }
                if (!mesh) continue;
                var part = new GameObject(r.name);
                part.transform.SetParent(dst, false);
                part.transform.localPosition = src.InverseTransformPoint(r.transform.position);
                part.transform.localRotation = Quaternion.Inverse(src.rotation) * r.transform.rotation;
                part.transform.localScale = Div(r.transform.lossyScale, src.lossyScale);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = part.AddComponent<MeshRenderer>();
                mr.sharedMaterials = solid ? Fill(solid, r.sharedMaterials.Length) : ghostMat ? r.sharedMaterials : Fill(FallbackMat, r.sharedMaterials.Length);
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.enabled = true;
                if (!demo || name == "body") fadeParts.Add(mr);
            }
            if (ghostMat)
            {
                var ghoster = dst.gameObject.AddComponent<MeshGhoster>();
                GhostMaterialField.SetValue(ghoster, ghostMat);
                ghoster.SetTransparency(1f);
                // The crease ghost is only see-through close to the camera (it's for players right on top of the
                // goalie). A race ghost should be faint at any distance, and fainter still when it's on top of you.
                foreach (var mr in dst.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (var m in mr.sharedMaterials)
                        if (m && m != ghostMat && m.shader == ghostMat.shader)
                        {
                            if (name == "stick") m.SetFloat("_BaseOpacity", 1f);   // some stick skins have a colour with alpha 0: only the tape would show
                            if (demo)   // one colour, no skins: white jerseys and clear sticks don't show on ice
                            {
                                m.SetTexture("_BaseMap", null); m.SetColor("_BaseColor", DemoColor);
                                m.SetShaderPassEnabled("SRPDefaultUnlit", true);
                                if (name == "stick") { m.SetFloat("_NearAlpha", DemoStickAlpha); m.SetFloat("_FarAlpha", DemoStickAlpha); continue; }
                            }
                            m.SetFloat("_NearAlpha", NearAlpha); m.SetFloat("_FarAlpha", FarAlpha);
                            m.SetFloat("_FadeNear", 1f); m.SetFloat("_FadeFar", 4f); m.SetFloat("_CameraFade", 1f);
                            fadeMats.Add(m);
                        }
            }
            return dst;
        }

        static string F(Material m, string prop) => m.HasProperty(prop) ? m.GetFloat(prop).ToString("0.##") : "?";

        static Vector3 Div(Vector3 a, Vector3 b) => new Vector3(b.x != 0 ? a.x / b.x : 1, b.y != 0 ? a.y / b.y : 1, b.z != 0 ? a.z / b.z : 1);

        static Material fallbackMat;
        static Material FallbackMat => fallbackMat ? fallbackMat : fallbackMat = Viz.SeeThrough(new Color(0.55f, 0.9f, 1f, 0.35f));

        static Material[] Fill(Material m, int n)
        {
            var a = new Material[n];
            for (int i = 0; i < n; i++) a[i] = m;
            return a;
        }

        /// <summary>Pose at `t` seconds into the run. Hidden before it starts and a moment after it finishes.</summary>
        public void Show(bool on, float t, Frame frame, Player you = null)
        {
            if (!root) return;
            on &= Run != null && Run.Count >= 2 && t <= Run.Time + Linger;
            if (root.activeSelf != on) root.SetActive(on);
            if (!on) return;
            var sp = new GhostSpace(frame);
            float[] s = Run.S;
            int n = Run.Count, lo = 0, hi = n - 1;
            if (t >= s[hi * GhostRun.Stride]) lo = hi;
            else while (hi - lo > 1) { int mid = (lo + hi) / 2; if (s[mid * GhostRun.Stride] <= t) lo = mid; else hi = mid; }
            int a = lo * GhostRun.Stride, b = Mathf.Min(lo + 1, n - 1) * GhostRun.Stride;
            float span = s[b] - s[a];
            float k = span > 1e-4f ? Mathf.Clamp01((t - s[a]) / span) : 0f;
            Pose(body, sp, s, a, b, k, 1);
            Pose(stick, sp, s, a, b, k, 8);
            puck.position = sp.World(Vector3.Lerp(V(s, a + 15), V(s, b + 15), k));
            var eye = Eye(you);
            if (eye.HasValue) FadeFrom(eye.Value);
        }

        /// <summary>The run starts over: without this the trail would jump back across the ice.</summary>
        public void Rewind() { if (trail) trail.Clear(); }

        /// <summary>Where you're looking from: the game's camera on screen, else your skater's camera, else your
        /// skater (a server-side bot has no camera on).</summary>
        Vector3? Eye(Player you)
        {
            var bc = CameraManager.GetActiveCamera();
            if (bc && bc.UnityCamera && bc.UnityCamera.enabled) { EyeSource = "screen camera"; return bc.transform.position; }
            if (you && you.PlayerCamera) { EyeSource = "skater camera"; return you.PlayerCamera.transform.position; }
            var b = BodySource(you);
            if (b) { EyeSource = "skater"; return b.position; }
            EyeSource = "none";
            return null;
        }

        /// <summary>Fades the skater and stick by how far they are from `eye`. Below a few percent they're switched
        /// off outright, so nothing of them is drawn over your puck. The cyan puck fades with them.</summary>
        public void FadeFrom(Vector3 eye)
        {
            if (!body) return;
            float d = Pack.Flat(body.position - eye).magnitude;
            float f = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(HideAt, ShowAt, d));
            if (f < 0.03f) f = 0f;
            if (fade >= 0f && Mathf.Abs(f - fade) < 0.01f && (f > 0f) == (fade > 0f)) return;
            fade = f;
            if (partsOn != f > 0f) { partsOn = f > 0f; foreach (var r in fadeParts) if (r) r.enabled = partsOn; }
            foreach (var m in fadeMats) if (m) { m.SetFloat("_NearAlpha", NearAlpha * f); m.SetFloat("_FarAlpha", (demo ? DemoBodyAlpha : FarAlpha) * f); }
            if (puckMat && !demo) { var c = PuckColor; c.a *= f; puckMat.color = c; puckMat.SetColor("_BaseColor", c); }
        }

        static void Pose(Transform tr, GhostSpace sp, float[] s, int a, int b, float k, int off)
        {
            tr.position = sp.World(Vector3.Lerp(V(s, a + off), V(s, b + off), k));
            tr.rotation = sp.World(Quaternion.Slerp(Q(s, a + off + 3), Q(s, b + off + 3), k));
        }

        static Vector3 V(float[] s, int i) => new Vector3(s[i], s[i + 1], s[i + 2]);
        static Quaternion Q(float[] s, int i) => new Quaternion(s[i], s[i + 1], s[i + 2], s[i + 3]);

        /// <summary>Puts the game's materials back (the ghost ones are per-instance) and removes the copy.</summary>
        public void Destroy()
        {
            if (!root) return;
            foreach (var gh in root.GetComponentsInChildren<MeshGhoster>(true)) gh.SetTransparency(0f);
            root.SetActive(false);   // Destroy only happens at the end of the frame
            Object.Destroy(root);
            foreach (var m in baked) if (m) Object.Destroy(m);
            if (puckMat) Object.Destroy(puckMat);
        }
    }

    /// <summary>Everything about the ghost for one drill, driven by five calls from whoever runs the rep: it loads
    /// your best run, records this one, replays the best, works out the split at each gate and keeps a faster clear.
    /// Needs only the rep's frame, the skater and the puck, so it can live with the client's view of a rep.</summary>
    internal sealed class GhostDriver
    {
        readonly string id;
        GhostRun best;
        GhostView view;
        GhostRecorder rec;
        Frame frame;
        Player player;
        Puck puck;

        /// <summary>Your time minus the ghost's at the last gate (negative = ahead). Null before the first gate or with no ghost.</summary>
        public float? Split { get; private set; }
        public GhostRun Best => best;
        public GhostView View => view;

        /// <summary>Loads the drill's ghost. One recorded before a layout change (start more than 2.5 m off) is
        /// thrown away, or its old time would block a new ghost.</summary>
        public GhostDriver(string drillId, Frame f, Vector3 layoutStart)
        {
            id = drillId; frame = f;
            best = Ghosts.Get(id);
            if (best == null) return;
            var s = best.S;
            Vector3 start = new GhostSpace(f).World(new Vector3(s[1], s[2], s[3]));
            if (Pack.Flat(start - layoutStart).magnitude > 2.5f) { Ghosts.Forget(id); best = null; }
        }

        public void OnRepStart(Frame f, Player p, Puck pk)
        {
            frame = f; player = p; puck = pk; Split = null;
            rec = new GhostRecorder(f);
            rec.Tick(0f, p, pk, force: true);
            if (best != null && view == null && p && p.PlayerBody) view = new GhostView(p, pk, best);
        }

        public void OnGate(int index, float elapsed)
        {
            rec?.Split(elapsed);
            if (best != null && index < best.Splits.Count) Split = elapsed - best.Splits[index];
        }

        public void OnTick(float elapsed)
        {
            rec?.Tick(elapsed, player, puck);
            view?.Show(Store.Config.Ghost, elapsed, frame, player);
        }

        /// <summary>Hides the ghost; keeps this run if it was a clear faster than the ghost (or there's none yet,
        /// e.g. records from before ghosts existed).</summary>
        public void OnResult(bool success, float time)
        {
            view?.Show(false, 0f, frame);
            if (success && rec != null && (best == null || time < best.Time))
            {
                rec.Tick(time, player, puck, force: true);
                var run = rec.Finish(time);
                if (run.Count >= 2)
                {
                    Ghosts.Set(id, run);
                    best = run;
                    if (view != null) view.Run = run;
                }
            }
            rec = null; Split = null;
        }

        public void OnStop()
        {
            view?.Destroy();
            view = null; rec = null; Split = null;
        }
    }
}
