"""Builds the Steam Workshop graphics from real in-game captures (workshop/raw/*.png, made by the mod's
PUCKCONTROL_CAPTURE mode) and the real drill geometry (workshop/raw/layouts.json, from the self-test dump).

HTML templates rendered by headless Chrome, then saved as JPEG under Steam's 1 MB preview limit.
Run: python3 -I tools/graphics/build.py
"""
import html
import json
import os
import subprocess
import sys
import tempfile

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RAW = os.path.join(ROOT, "workshop", "raw")
OUT = os.path.join(ROOT, "workshop", "images")
CHROME = "google-chrome-stable"

FONTS = '<link href="https://fonts.googleapis.com/css2?family=Barlow+Condensed:ital,wght@1,700;1,800&family=Inter:wght@400;600;700&display=block" rel="stylesheet">'
BASE_CSS = """
:root { --navy:#0a0e18; --ice:#eef4f9; --green:#33ff73; --orange:#ff7a1a; --blue:#4099ff; --gold:#ffcc33; --dim:#a9b4c2; }
* { box-sizing:border-box; margin:0; padding:0; }
html, body { background:var(--navy); color:var(--ice); font-family:Inter, sans-serif; overflow:hidden; }
.word { font-family:'Barlow Condensed', sans-serif; font-style:italic; font-weight:800; line-height:.86; letter-spacing:-.01em; text-transform:uppercase; }
"""

# (raw capture, title, line): a captioned action shot. Title None: a UI screenshot that speaks for itself
# (its prompts sit at the bottom, where a caption would cover them), saved as-is.
GALLERY = [
    ("snake", "Snake", "Green gates show your line. Clock, medal pace and counters up top."),
    ("ping-picked", None, None),   # PUCKCONTROL_CAPTURE_ONLY=ping; captures show made-up pings (Ping.Mask)
    ("menu", None, None),
    ("panel-shoot", None, None),
    ("result", "Every rep timed", "Bronze for finishing, Silver for pace, Gold for pace with zero mistakes. Bests are saved."),
    ("menu-shoot", None, None),
    ("hands", "Stickhandle Lane", "Every touch that sends the puck forehand to backhand counts. Stay between the blue lines."),
    ("menu-options", None, None),
]

DRILL_NOTES = {
    "push": "Steer with A / D taps", "carry": "Poke it ahead, skate onto it", "left": "Turn while keeping the puck",
    "right": "The harder turn", "snake": "Small taps around cones", "eight": "Switch edges mid-way",
    "hands": "Forehand to backhand on the move", "behind": "Wrap around the net", "circuit": "All of it, against the clock",
}


def render(html_text, path_png, w, h):
    with tempfile.NamedTemporaryFile("w", suffix=".html", dir=RAW, delete=False) as f:
        f.write(html_text)
        page = f.name
    try:
        subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--allow-file-access-from-files",
                        f"--window-size={w},{h}", "--virtual-time-budget=8000", f"--screenshot={path_png}",
                        "file://" + page], check=True, capture_output=True, timeout=120)
    finally:
        os.unlink(page)


# Workshop images live in the uploader's Steam Cloud space for Puck, which is only ~976 KB per account,
# shared by the icon and every gallery image. Gallery shots go out at 1280x720 under 100 KB each.
GALLERY_SIZE, GALLERY_LIMIT = (1280, 720), 100_000


def to_jpeg(png, jpg, limit=1_000_000, size=None):
    im = Image.open(png).convert("RGB")
    if size:
        im = im.resize(size, Image.LANCZOS)
    for q in (92, 88, 84, 80, 75, 70, 65, 60):
        im.save(jpg, "JPEG", quality=q, optimize=True, progressive=True)
        if os.path.getsize(jpg) < limit:
            break
    os.unlink(png)
    return os.path.getsize(jpg), q


def preview_html():
    # Split square: first-person hero shot on top (gate, cone, blade and puck all visible),
    # solid wordmark panel below. hero.png (1920x1080), source window x 364-1516, y 40-760.
    k = 640 / 720
    return f"""<!doctype html><html><head><meta charset="utf-8">{FONTS}<style>{BASE_CSS}
body {{ width:1024px; height:1024px; position:relative; }}
.img {{ position:absolute; left:0; top:0; width:1024px; height:640px;
        background:url('hero.png') {-364*k:.0f}px {-40*k:.0f}px / {1920*k:.0f}px auto no-repeat; }}
.fade {{ position:absolute; left:0; right:0; top:575px; height:65px; background:linear-gradient(180deg, rgba(10,14,24,0), var(--navy)); }}
.panel {{ position:absolute; left:0; right:0; top:640px; bottom:0; background:var(--navy); }}
.pill {{ position:absolute; left:52px; top:46px; font:700 25px Inter; letter-spacing:.14em; text-transform:uppercase; color:var(--navy);
         background:var(--green); padding:9px 16px 8px; border-radius:6px; box-shadow:0 4px 18px rgba(10,14,24,.25); }}
.lock {{ position:absolute; left:50px; right:40px; top:652px; }}
.w {{ font-size:160px; }}
.meta {{ position:absolute; left:56px; bottom:40px; font:600 26px Inter; letter-spacing:.06em; color:var(--dim); text-transform:uppercase; }}
.meta b {{ color:#fff; font-weight:700; }}
.dot {{ display:inline-block; width:9px; height:9px; border-radius:50%; margin:0 14px 4px; vertical-align:middle; }}
</style></head><body><div class="img"></div><div class="fade"></div><div class="panel"></div>
<div class="pill">Hockey training</div>
<div class="lock"><div class="word w" style="color:#fff">Puck</div><div class="word w" style="color:var(--green)">Academy</div></div>
<div class="meta"><b>9 drills</b><span class="dot" style="background:var(--orange)"></span><b>8 shooting spots</b><span class="dot" style="background:var(--gold)"></span>medals</div>
</body></html>"""


def gallery_html(name, title, line):
    return f"""<!doctype html><html><head><meta charset="utf-8">{FONTS}<style>{BASE_CSS}
body {{ width:1920px; height:1080px; position:relative; }}
.bg {{ position:absolute; inset:0; background:url('{name}.png') center/cover; }}
.shade {{ position:absolute; left:0; right:0; bottom:0; height:300px; background:linear-gradient(180deg, rgba(10,14,24,0), rgba(10,14,24,.92) 62%); }}
.cap {{ position:absolute; left:72px; right:72px; bottom:58px; display:flex; align-items:flex-end; gap:40px; }}
.txt {{ flex:1; }}
.t {{ font-size:96px; color:#fff; }}
.l {{ margin-top:14px; font:500 30px Inter; color:var(--ice); max-width:1250px; }}
.brand {{ text-align:right; }}
.brand .word {{ font-size:46px; line-height:.9; }}
</style></head><body><div class="bg"></div><div class="shade"></div>
<div class="cap"><div class="txt"><div class="word t">{html.escape(title)}</div><div class="l">{html.escape(line)}</div></div>
<div class="brand"><div class="word">Puck <span style="color:var(--green)">Academy</span></div></div></div>
</body></html>"""


def drills_html(layouts):
    cells = []
    for i, d in enumerate(layouts):
        cells.append(f"""<div class="cell"><svg viewBox="0 0 540 200">{rink_svg(d)}</svg>
<div class="lab"><span class="num">{i + 1}</span><span class="word nm">{html.escape(d['name'].replace('Final: ', ''))}</span></div>
<div class="note">{html.escape(DRILL_NOTES.get(d['id'], ''))}</div></div>""")
    return f"""<!doctype html><html><head><meta charset="utf-8">{FONTS}<style>{BASE_CSS}
body {{ width:1920px; height:1080px; padding:56px 80px; }}
h1 {{ font-size:84px; color:#fff; }} h1 span {{ color:var(--green); }}
.sub {{ margin-top:8px; font:500 26px Inter; color:var(--dim); }}
.grid {{ margin-top:30px; display:grid; grid-template-columns:repeat(3, 540px); justify-content:space-between; gap:22px 0; }}
.cell svg {{ width:100%; height:auto; display:block; }}
.lab {{ margin-top:10px; display:flex; align-items:baseline; gap:12px; }}
.num {{ font:700 22px Inter; color:var(--navy); background:var(--green); border-radius:5px; padding:2px 9px; }}
.nm {{ font-size:38px; color:#fff; }}
.note {{ margin-top:4px; font:500 19px Inter; color:var(--dim); }}
</style></head><body><h1 class="word">9 drills. <span>One skill.</span></h1>
<div class="sub">From your first push to a full timed circuit. Each drill repeats until you pick another.</div>
<div class="grid">{''.join(cells)}</div></body></html>"""


def rink_svg(d):
    """Top-down, target net on the right, zoomed to the drill (real geometry from the self-test dump)."""
    hx, hz = d["rink"]
    s = 1 if d["netOut"][1] > 0 else -1
    W, H = 540, 200
    def F(v):  # world [x, z] -> drill frame (forward = toward the target net, right = player's right)
        return v[1] * s, v[0] * s
    mz = abs(d["mouth"][1])
    pts = [F(d["start"])] + [F(p) for g in d["gates"] for p in g] + [F(c) for c in d["cones"]]
    if d["lane"]: pts += [F(d["lane"][0]), F(d["lane"][1])]
    if d["net"]: pts += [(mz + 1.5, 0), (mz - 3, 0)]
    fx = [p[0] for p in pts]; fy = [p[1] for p in pts]
    cx, cy = (min(fx) + max(fx)) / 2, (min(fy) + max(fy)) / 2
    k = min((W - 40) / max(8, max(fx) - min(fx)), (H - 36) / max(6, max(fy) - min(fy)))
    def P(v):
        x, y = F(v)
        return W / 2 + (x - cx) * k, H / 2 + (y - cy) * k
    def Pf(x, y):
        return W / 2 + (x - cx) * k, H / 2 + (y - cy) * k
    out = ['<defs><clipPath id="c"><rect width="540" height="200" rx="14"/></clipPath></defs><g clip-path="url(#c)">',
           '<rect width="540" height="200" fill="#121a2a"/>']
    x0, y0 = Pf(-hz, -hx); x1, y1 = Pf(hz, hx)
    out.append(f'<rect x="{x0:.1f}" y="{y0:.1f}" width="{x1-x0:.1f}" height="{y1-y0:.1f}" rx="{8.5*k:.1f}" fill="#18233a" stroke="#2c3a58" stroke-width="3"/>')
    for z, col in ((0, "#6b2a3a"), (-mz, "#4a2834"), (mz, "#4a2834")):
        a, b = Pf(z, -hx), Pf(z, hx)
        out.append(f'<line x1="{a[0]:.1f}" y1="{a[1]:.1f}" x2="{b[0]:.1f}" y2="{b[1]:.1f}" stroke="{col}" stroke-width="2"/>')
    nh = d["netHalf"]; n0 = Pf(mz, -nh)
    out.append(f'<rect x="{n0[0]:.1f}" y="{n0[1]:.1f}" width="{1.1*k:.1f}" height="{2*nh*k:.1f}" fill="#ff4d5e"/>')
    if d["lane"]:
        a, b, w = P(d["lane"][0]), P(d["lane"][1]), d["lane"][2] * k
        for o in (-w, w):
            out.append(f'<line x1="{a[0]:.1f}" y1="{a[1]+o:.1f}" x2="{b[0]:.1f}" y2="{b[1]+o:.1f}" stroke="#4099ff" stroke-width="3"/>')
    path = [P(d["start"])] + [P([(g[0][0] + g[1][0]) / 2, (g[0][1] + g[1][1]) / 2]) for g in d["gates"]]
    if d["net"]:
        path += [Pf(mz - 1.5, 0), Pf(mz + 0.3, 0)]
    out.append('<polyline fill="none" stroke="#eef4f9" stroke-opacity=".5" stroke-width="2" stroke-dasharray="5 5" points="' + " ".join(f"{x:.1f},{y:.1f}" for x, y in path) + '"/>')
    for g in d["gates"]:
        a, b = P(g[0]), P(g[1])
        out.append(f'<line x1="{a[0]:.1f}" y1="{a[1]:.1f}" x2="{b[0]:.1f}" y2="{b[1]:.1f}" stroke="#33ff73" stroke-width="3.5" stroke-linecap="round"/>')
    for c in d["cones"]:
        x, y = P(c)
        out.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="7" fill="#e5352b"/>')
    x, y = P(d["start"])
    out.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="8" fill="none" stroke="#4099ff" stroke-width="3.5"/></g>')
    return "".join(out)


def main():
    os.makedirs(OUT, exist_ok=True)
    report = []
    render(preview_html(), os.path.join(OUT, "preview.png"), 1024, 1024)
    report.append(("preview.jpg", *to_jpeg(os.path.join(OUT, "preview.png"), os.path.join(OUT, "preview.jpg"))))
    layouts = json.load(open(os.path.join(RAW, "layouts.json")))
    total = len(GALLERY) + 1
    for f in os.listdir(OUT):   # the gallery is rebuilt whole
        if f[:2].isdigit() and f.endswith(".jpg"):
            os.unlink(os.path.join(OUT, f))
    for i, (name, title, line) in enumerate(GALLERY, 1):
        png = os.path.join(OUT, f"{i:02d}-{name}.png")
        if title is None:
            Image.open(os.path.join(RAW, name + ".png")).save(png)
        else:
            render(gallery_html(name, title, line), png, 1920, 1080)
        report.append((f"{i:02d}-{name}.jpg", *to_jpeg(png, png[:-4] + ".jpg", GALLERY_LIMIT, GALLERY_SIZE)))
    png = os.path.join(OUT, f"{total:02d}-drills.png")
    render(drills_html(layouts), png, 1920, 1080)
    report.append((f"{total:02d}-drills.jpg", *to_jpeg(png, png[:-4] + ".jpg", GALLERY_LIMIT, GALLERY_SIZE)))
    for name, size, q in report:
        print(f"{name:22} {size/1024:6.0f} KB  (jpeg q{q})")
    print(f"{'total':22} {sum(r[1] for r in report)/1024:6.0f} KB  (Steam Cloud budget for Puck: ~976 KB)")


if __name__ == "__main__":
    sys.exit(main())
