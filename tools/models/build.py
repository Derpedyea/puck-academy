"""Builds the course pieces in Blender and packs them for the mod.

    blender -b --factory-startup --python-exit-code 1 --python tools/models/build.py -- OUTDIR

Writes OUTDIR/<piece>.glb (to look at) and OUTDIR/models.bin (what the mod loads, see Kit.Model in src/Pieces.cs).
Copy models.bin to assets/pieces/ and rebuild the mod; then retake the shelf pictures (PUCKCONTROL_CAPTURE_ONLY=pieces).

Blender axes here: X = the skater's right, Y = the way you skate, Z = up. That is Unity's (x, z, y) in the game.
Sizes follow Pieces.Solid. Match the rink's continuous white boards, yellow kick and thin blue rail.
Keep the joints flush when pieces meet. Gate markers stay below the skater's sightline.

One material for everything: a small palette picture, u = colour, v = how open the spot is (baked corner shade)."""
import bpy, bmesh, sys, os, math, struct
from mathutils import Vector
from mathutils.bvhtree import BVHTree

if not bpy.app.background:
    raise RuntimeError("Run in background mode with --factory-startup, as shown above.")

OUT = sys.argv[sys.argv.index("--") + 1]
PALETTE = [  # same order as Pieces.Palette
    ("board", 0xf4f4f4), ("kick", 0xffcc00), ("cap", 0x175ce6), ("rubber", 0x262b31),
    ("red", 0xf2331f), ("post", 0x11ad57), ("white", 0xffffff),
    ("tread", 0x191d24), ("graphite", 0x424d5d), ("steel", 0xa3b4c6)]
COL = {n: i for i, (n, _) in enumerate(PALETTE)}
parts = []


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def link(name, mesh):
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return obj


def part(o, col, w=0.0):
    """Done with a part: chamfer it, flatten the shading of its big faces, remember its colour."""
    if w:
        bevel = o.modifiers.new("Chamfer", 'BEVEL')
        bevel.width = w
        bevel.segments = 1
        bevel.limit_method = 'ANGLE'
        bevel.angle_limit = math.radians(30)
        bevel.harden_normals = True
        bevel.face_strength_mode = 'FSTR_NEW'
    normal = o.modifiers.new("Face normals", 'WEIGHTED_NORMAL')
    normal.keep_sharp = True
    normal.use_face_influence = bool(w)
    parts.append((o, col)); return o


def sweep(col, prof, path):
    """A closed outline (across, up) carried along a path of (point, across direction)."""
    bm = bmesh.new(); rings = []
    for p, n in path:
        rings.append([bm.verts.new((p[0] + n[0] * a, p[1] + n[1] * a, z)) for a, z in prof])
    k = len(prof)
    for r, s in zip(rings, rings[1:]):
        for i in range(k): bm.faces.new((r[i], r[(i + 1) % k], s[(i + 1) % k], s[i]))
    bm.faces.new(rings[0]); bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("s"); bm.to_mesh(me); bm.free()
    me.shade_smooth()
    bm = bmesh.new(); bm.from_mesh(me)
    for e in bm.edges:
        if len(e.link_faces) == 2 and e.calc_face_angle(0) > math.radians(34): e.smooth = False
    bm.to_mesh(me); bm.free()
    return part(link("s", me), col)


def board(w, h, curved=False, gap=False):
    """Sweep the same profile for straight and corner sections, including the raised puck gap."""
    if curved:
        path = []
        for i in range(13):  # same twelve sections as Pieces.Solid
            a = math.pi / 2 * i / 12
            d = Vector((-math.sin(a), math.cos(a)))
            path.append((Vector((1.5, -1.5)) + 2.89 * d, d))
    else:
        path = [((-w / 2, 0), (0, 1)), ((w / 2, 0), (0, 1))]

    # Profile halves run from the ice to the top. Mirror to get the other face.
    def strip(col, side):
        sweep(col, side + [(-x, z) for x, z in reversed(side)], path)

    if gap:
        # A rolled red edge marks the open underside. The boots match the two solid feet.
        for s in (-1, 1):
            x = sorted((s * 1.34, s * 1.5))
            bm = bmesh.new()
            bmesh.ops.create_cube(bm, size=1)
            bmesh.ops.scale(bm, vec=(x[1] - x[0], 0.5, 0.34), verts=bm.verts[:])
            # Leave a vertical sole below the taper so the bevel keeps the full 0.5 m footprint.
            bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:],
                                   plane_co=(0, 0, -0.08), plane_no=(0, 0, 1))
            for v in bm.verts:
                if v.co.z > 0: v.co.y *= 0.5
            me = bpy.data.meshes.new("boot")
            bm.to_mesh(me); bm.free()
            me.shade_smooth()
            o = link("boot", me)
            o.location = (sum(x) / 2, 0, 0.17)
            part(o, "rubber", 0.022)
        strip("red", [(0.074, 0.30), (0.114, 0.318), (0.13, 0.35), (0.13, 0.43), (0.116, 0.45)])
        base = 0.45
    else:
        base = 0.26 if h > 1 else 0.16
        strip("kick", [(0.118, 0), (0.13, 0.012), (0.13, base - 0.01), (0.12, base)])
    strip("board", [(0.12, base), (0.12, base + 0.15), (0.12, h - 0.18), (0.12, h - 0.06)])
    strip("cap", [(0.122, h - 0.06), (0.135, h - 0.047), (0.135, h - 0.018), (0.117, h)])


def lathe(col, prof, x, segments=12):
    # Sweep the profile using Blender's Screw modifier, then weld the axis and seam.
    profile = bpy.data.meshes.new("profile")
    profile.from_pydata([(r, 0, z) for r, z in prof], [(i, i + 1) for i in range(len(prof) - 1)], [])
    o = link(col, profile)
    o.location.x = x
    screw = o.modifiers.new("Lathe", 'SCREW')
    screw.steps = screw.render_steps = segments
    screw.axis = 'Z'
    screw.use_normal_calculate = True
    bm = bmesh.new()
    bm.from_object(o, bpy.context.evaluated_depsgraph_get())
    o.modifiers.clear()
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-5)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    for face in bm.faces: face.smooth = True
    for e in bm.edges:
        if len(e.link_faces) == 2 and e.calc_face_angle(0) > math.radians(34): e.smooth = False
    me = bpy.data.meshes.new(col)
    bm.to_mesh(me); bm.free()
    o.data = me
    parts.append((o, col)); return o


def posts(w, finish=False):
    """A matched pair of ice markers. Finish markers have two white bands and a red cap."""
    for s in (-1, 1):
        x = s * w / 2
        # Snake places a cone 0.35 m from the gate end. Its base takes up 0.20 m.
        foot = 0.215 if finish else 0.14
        lathe("rubber", [(0, 0), (foot, 0), (foot, 0.04), (foot - 0.02, 0.068), (0.11, 0.08), (0, 0.08)], x)
        col = "red" if finish else "post"
        base = 0.15 if finish else 0.115
        lathe(col, [(0, 0.065), (base, 0.065), (base, 0.105), (0.113, 0.33), (0, 0.33)], x)
        lathe("white", [(0, 0.33), (0.113, 0.33), (0.1, 0.41), (0, 0.41)], x)
        if finish:
            lathe("red", [(0, 0.41), (0.1, 0.41), (0.1, 0.68), (0, 0.68)], x)
            lathe("white", [(0, 0.68), (0.1, 0.68), (0.1, 0.76), (0, 0.76)], x)
        z = 0.76 if finish else 0.41
        lathe(col, [(0, z), (0.1, z), (0.095, z + 0.10), (0.075, z + 0.12), (0, z + 0.12)], x)


def tire():
    """Rounded sidewalls, a recessed bead, and two staggered rows of angled tread blocks."""
    section = [(0.29, 0.05), (0.32, 0.01), (0.49, 0.0), (0.57, 0.02), (0.62, 0.065),
               (0.62, 0.26), (0.575, 0.295), (0.52, 0.314), (0.48, 0.318), (0.47, 0.308),
               (0.365, 0.308), (0.35, 0.32), (0.313, 0.313), (0.29, 0.275)]
    lathe("rubber", section + section[:1], 0, 32)
    for side in (-1, 1):
        for n in range(24):
            a = (n + side * 0.21) * math.tau / 24
            # The outer edge slopes back at the shoulder.
            profile = [(-0.01, 0.17), (0.03, 0.17), (0.03, 0.245), (0.006, 0.288), (-0.025, 0.27)]
            if side < 0: profile = [(x, 0.32 - h) for x, h in profile]
            path = []
            for offset in (-0.105, 0.105):
                d = Vector((math.cos(a + offset), math.sin(a + offset)))
                path.append((d * 0.62, d))
            o = sweep("tread", profile, path)
            for v in o.data.vertices:
                t = (v.co.z - 0.16) * 0.36
                v.co.x -= math.sin(a) * t
                v.co.y += math.cos(a) * t


def shell(col, layers, x=0):
    """Stack chamfered horizontal outlines. Each level gives height, half lengths and corner cut."""
    bm = bmesh.new()
    last = None
    for z, a, b, c in layers:
        ring = [bm.verts.new((x + u, v, z)) for u, v in
                ((a-c, b), (-a+c, b), (-a, b-c), (-a, -b+c),
                 (-a+c, -b), (a-c, -b), (a, -b+c), (a, b-c))]
        if last is None: bm.faces.new(ring[::-1])
        else:
            for j in range(8): bm.faces.new((last[j-1], last[j], ring[j], ring[j-1]))
        last = ring
    bm.faces.new(last)
    me = bpy.data.meshes.new(col); bm.to_mesh(me); bm.free()
    parts.append((link(col, me), col))


def deke():
    """A taped shaft and two injection-moulded, weighted feet with visible pin locks."""
    for s in (-1, 1):
        x = 1.03 * s
        shell("rubber", [(0, .155, .22, .05), (.025, .17, .23, .05), (.085, .17, .23, .05)], x)
        shell("cap", [(.085, .166, .222, .05), (.31, .138, .172, .045),
                      (.425, .125, .134, .04), (.46, .10, .108, .028)], x)
        shell("tread", [(.46, .065, .068, .038), (.473, .06, .06, .034)], x)
        shell("steel", [(.473, .032, .032, .02), (.483, .028, .028, .017)], x)
    profile = [(-.07, .31), (-.045, .285), (.045, .285), (.07, .31), (.07, .38), (.045, .405), (-.045, .405), (-.07, .38)]
    spans = [-1.05, -.76, -.665, -.62, -.586, .586, .62, .665, .76, 1.05]
    for col, a, b in zip(("rubber", "white", "rubber", "white", "graphite", "white", "rubber", "white", "rubber"), spans, spans[1:]):
        sweep(col, profile, [((a, 0), (0, 1)), ((b, 0), (0, 1))])


def rebounder():
    """A continuous elastic band between two steel plates with an open carrying handle."""
    shell("rubber", [(0, 1.38, .175, .06), (.032, 1.40, .19, .065), (.056, 1.40, .19, .065)])
    shell("kick", [(.056, 1.364, .18, .075), (.072, 1.38, .2, .085),
                   (.218, 1.38, .2, .085), (.234, 1.364, .18, .075)])
    shell("graphite", [(.234, 1.4, .19, .066), (.292, 1.4, .19, .066), (.312, 1.38, .17, .06)])
    for s in (-1, 1):
        # End fasteners and a pair of white aiming chevrons on the cover.
        for x in (1.12, 1.288):
            lathe("steel", [(0, .311), (.047, .311), (.047, .333), (.035, .341), (0, .341)], s*x, 6)
        for x in (.78, .94):
            sweep("white", [(-.034, .311), (.034, .311), (.034, .315), (-.034, .315)],
                  [(((x + d)*s, y), (1, 0)) for d, y in ((0, -.135), (-.115, 0), (0, .135))])
    handle = [(-.334, .307), (-.334, .42), (-.26, .50), (.26, .50), (.334, .42), (.334, .307),
              (.26, .307), (.26, .394), (.223, .427), (-.223, .427), (-.26, .394), (-.26, .307)]
    sweep("cap", handle, [((0, -.044), (1, 0)), ((0, .044), (1, 0))])


PIECES = {
    "tire": tire, "deke": deke, "rebound": rebounder,
    "wall": lambda: board(3, 2), "wallw": lambda: board(6, 2), "low": lambda: board(3, 1),
    "slot": lambda: board(3, 1.2, gap=True), "curve": lambda: board(3, 2, curved=True),
    "gate": lambda: posts(4.5), "gatew": lambda: posts(8), "finish": lambda: posts(5, finish=True)}


def rays(n):
    out = []
    for i in range(n):
        z = 1 - (i + 0.5) / n; r = math.sqrt(1 - z * z); a = i * 2.399963
        out.append((r * math.cos(a), r * math.sin(a), z))
    return out


RAYS, FINE = rays(96), rays(400)


def around(n, rays=None):
    t = Vector((1, 0, 0)) if abs(n.x) < 0.8 else Vector((0, 1, 0))
    a = n.cross(t).normalized(); b = n.cross(a)
    return [a * x + b * y + n * z for x, y, z in rays or RAYS]


def open_sky(tree, p, n, reach=0.7):
    """0 = boxed in, 1 = nothing near. The ice counts as something near."""
    got = tot = 0.0
    for (x, y, z), d in zip(FINE, around(n, FINE)):
        tot += z; hit = tree.ray_cast(p + n * 0.004, d, reach)[3]
        if d.z < -1e-4 and -p.z / d.z >= 0: hit = min(hit if hit is not None else reach, (p.z + 0.004) / -d.z)
        got += z * (1 if hit is None else min(1, (hit / reach)) ** 0.7)
    return got / tot


def pack(name):
    global parts
    reset(); parts = []
    PIECES[name]()
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    V, N, C, F = [], [], [], []; closed = [0, 0]
    for o, col in parts:
        e = o.evaluated_get(dg); me = e.to_mesh(); me.calc_loop_triangles(); m = o.matrix_world
        rot = m.to_3x3()
        # faces point outward? Only a closed part can tell, so ask before anything hidden is dropped
        bm = bmesh.new(); bm.from_mesh(me)
        if all(e.is_manifold for e in bm.edges):
            closed[0] += 1
            assert bm.calc_volume(signed=True) * rot.determinant() > 0, f"{name}: a {col} part is inside out"
        else: closed[1] += 1
        bm.free()
        for t in me.loop_triangles:
            if t.area < 1e-8: continue
            b = len(V)
            for l in t.loops:
                V.append(m @ me.vertices[me.loops[l].vertex_index].co); N.append((rot @ me.corner_normals[l].vector).normalized()); C.append(COL[col])
            F.append((b, b + 1, b + 2))
        e.to_mesh_clear()
    print(f"CHECK {name}: {closed[0]} closed parts face outward, {closed[1]} open")
    tree = BVHTree.FromPolygons(V, F)
    keep = []
    for f in F:   # drop what nobody can ever see
        a, b, c = (V[i] for i in f); n = (b - a).cross(c - a).normalized(); seen = False
        if n.z < -0.9 and max(a.z, b.z, c.z) < 0.04: continue
        for q in ((1/3, 1/3, 1/3), (.9, .05, .05), (.05, .9, .05), (.05, .05, .9), (.48, .48, .04), (.04, .48, .48), (.48, .04, .48)):
            p = a * q[0] + b * q[1] + c * q[2] + n * 0.0015
            if any(tree.ray_cast(p, d, 12)[3] is None and (d.z > 0 or p.z / -d.z > 0.06) for d in around(n)): seen = True; break
        if seen: keep.append(f)
    memo, index, verts, tris = {}, {}, [], []
    for f in keep:
        t = []
        for i in f:
            k = (*(round(v, 4) for v in V[i]), *(round(v, 2) for v in N[i]))
            if k not in memo: memo[k] = open_sky(tree, V[i], N[i])
            key = (k, C[i])
            if key not in index: index[key] = len(verts); verts.append((V[i], N[i], C[i], memo[k]))
            t.append(index[key])
        if len(set(t)) == 3: tris.append(t)
    return verts, tris


def preview(name, verts, tris, img):
    """The packed mesh again as a GLB, so what is checked is what ships."""
    reset()
    me = bpy.data.meshes.new(name); me.from_pydata([v[0] for v in verts], [], tris)
    uv = me.uv_layers.new(name="UVMap")
    for l in me.loops: _, _, c, a = verts[l.vertex_index]; uv.data[l.index].uv = ((c + 0.5) / 16, 0.5 / 64 + a * 63 / 64)
    me.shade_smooth(); me.normals_split_custom_set_from_vertices([v[1] for v in verts])
    link(name, me)
    m = bpy.data.materials.new("pal")
    if bpy.app.version < (5, 0, 0): m.use_nodes = True
    m.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.6
    t = m.node_tree.nodes.new("ShaderNodeTexImage")
    t.image = bpy.data.images.load(img)
    m.node_tree.links.new(t.outputs[0], m.node_tree.nodes["Principled BSDF"].inputs["Base Color"])
    me.materials.append(m)
    bpy.ops.export_scene.gltf(filepath=f"{OUT}/{name}.glb", export_format="GLB")


def palette(path):
    im = bpy.data.images.new("pal", 16, 64); px = [0.0] * (16 * 64 * 4)
    for y in range(64):
        for x in range(16):
            h = PALETTE[min(x, len(PALETTE) - 1)][1]; s = 0.5 + 0.5 * y / 63
            px[(y * 16 + x) * 4:(y * 16 + x) * 4 + 4] = [(h >> 16 & 255) / 255 * s, (h >> 8 & 255) / 255 * s, (h & 255) / 255 * s, 1]
    im.pixels = px; im.filepath_raw = path; im.file_format = "PNG"; im.save()


os.makedirs(OUT, exist_ok=True)
blob = struct.pack("<4sH", b"PCM1", len(PIECES))
done = {n: pack(n) for n in PIECES}
reset(); palette(OUT + "/palette.png")
for n, (verts, tris) in done.items():
    assert len(verts) < 65536
    blob += struct.pack("<B", len(n)) + n.encode() + struct.pack("<HH", len(verts), len(tris))
    for p, nn, c, a in verts:   # millimetres; Blender's x, z, y is Unity's x, y, z
        blob += struct.pack("<hhhbbbBB", *(round(v * 1000) for v in (p.x, p.z, p.y)), *(round(v * 127) for v in (nn.x, nn.z, nn.y)), c, round(max(0, min(1, a)) * 255))
    for a, b, c in tris: blob += struct.pack("<HHH", a, c, b)   # swapping two axes turns the faces round
    preview(n, verts, tris, OUT + "/palette.png")
    print(f"PIECE {n}: {len(verts)} verts, {len(tris)} tris")
open(OUT + "/models.bin", "wb").write(blob)
print("BIN", len(blob))
