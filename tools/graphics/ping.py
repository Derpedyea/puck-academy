"""Ping practice graphics for the Steam page (uploaded by hand), in the gallery's style (build.py).
Needs workshop/raw/ping-hud.png and ping-picked.png from a PUCKCONTROL_CAPTURE_ONLY=ping capture
(captures show made-up pings, Ping.Mask). Writes workshop/extra/*.jpg.
Run: python3 -I tools/graphics/ping.py      THUMBS=<png> also writes a thumbnail-size check sheet

Rules (steampageanalyzer.com/blog/steam-screenshot-guide, howtomarketagame.com):
  - thumbnail test: everything that matters reads at ~300 px wide (gallery) / ~230 px (browse grid icon),
    so no body text on images: one short headline, big numbers, the rest goes in the description
  - at most 2-3 images with text on them; lead with gameplay, UI visible
  1-hook   gameplay frame, the ping tag magnified, headline only
  2-tab    the PING tab, cropped and enlarged, no overlay (the UI explains itself)
  3-proof  sim vs a real connection: two bars on one ms scale, big numbers
  icon-ping the square Workshop icon with a NEW banner that reads at browse-grid size
"""
import os
import sys

from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build  # noqa: E402

OUT = os.path.join(build.ROOT, "workshop", "extra")

# tools/check-lag-real.sh, 2026-11-11: key press until your own skater visibly moves, median of 10 presses.
# Real: dedicated server + client, relay 0 -> 220 ms, 100 ms -> 325 ms. Sim: host, 0 -> 246 ms, 100 -> 349 ms.
REAL_ADDED, SIM_ADDED = 325 - 220, 349 - 246

CSS = build.BASE_CSS + """
body { width:1920px; height:1080px; position:relative; }
.brand { position:absolute; right:72px; bottom:58px; font-size:46px; color:#fff; }
.brand span { color:var(--green); }
h1 { color:#fff; } h1 em { font-style:inherit; color:var(--green); }
"""
BRAND = '<div class="word brand">Puck <span>Academy</span></div>'


def page(body, extra=""):
    return f'<!doctype html><html><head><meta charset="utf-8">{build.FONTS}<style>{CSS}{extra}</style></head><body>{body}</body></html>'


def hook():
    # the HUD tag sits at x 30-262, y 30-72 of the 1920x1080 capture; magnify it so it reads as a thumbnail
    x, y, w, h, k = 22, 24, 248, 54, 4.6
    bx, by = 72, 150
    return page(f"""
<div style="position:absolute;inset:0;background:url('ping-hud.png') center/cover"></div>
<div style="position:absolute;left:0;top:0;width:1300px;height:1080px;background:linear-gradient(90deg,rgba(10,14,24,.7),rgba(10,14,24,0))"></div>
<div style="position:absolute;left:0;right:0;bottom:0;height:520px;background:linear-gradient(180deg,rgba(10,14,24,0),rgba(10,14,24,.95) 55%)"></div>
<svg style="position:absolute;inset:0" width="1920" height="1080">
  <rect x="{x}" y="{y}" width="{w}" height="{h}" fill="none" stroke="#33ff73" stroke-width="3" rx="4"/>
  <line x1="{x}" y1="{y + h}" x2="{bx}" y2="{by}" stroke="#33ff73" stroke-width="3"/>
  <line x1="{x + w}" y1="{y + h}" x2="{bx + w * k}" y2="{by}" stroke="#33ff73" stroke-width="3"/>
</svg>
<div style="position:absolute;left:{bx}px;top:{by}px;width:{w * k}px;height:{h * k}px;border:4px solid var(--green);border-radius:10px;
  background:url('ping-hud.png') {-x * k}px {-y * k}px / {1920 * k}px auto no-repeat;box-shadow:0 18px 60px rgba(0,0,0,.5)"></div>
<h1 class="word" style="position:absolute;left:72px;bottom:56px;font-size:168px">Practice at your<br><em>online ping</em></h1>{BRAND}""")


def tab():
    # the menu panel is x 338-1582, y 132-948 of the capture: crop to it and fill the height
    px, py, pw, ph = 338, 132, 1244, 816
    k = 1000 / ph
    w = pw * k
    return page(f"""<div style="position:absolute;left:{(1920 - w) / 2:.0f}px;top:40px;width:{w:.0f}px;height:1000px;border-radius:12px;
  background:url('ping-picked.png') {-px * k:.1f}px {-py * k:.1f}px / {1920 * k:.1f}px auto no-repeat;box-shadow:0 24px 80px rgba(0,0,0,.6)"></div>""")


def proof():
    L, W, MAX = 72, 1300, 110     # bars: 0..110 ms over 1300 px

    def bar(y, name, ms, col):
        return f"""<div class="bn" style="top:{y}px">{name}</div>
<div class="bar" style="top:{y + 92}px;width:{ms * W / MAX:.0f}px;background:{col}"></div>
<div class="word bv" style="top:{y + 66}px;left:{L + ms * W / MAX + 36:.0f}px">+{ms}<small> ms</small></div>"""
    return page(f"""<h1 class="word" style="position:absolute;left:72px;top:60px;font-size:150px">Lag that <em>matches online</em></h1>
<div class="g" style="left:{L}px"></div><div class="g" style="left:{L + 100 * W / MAX:.0f}px"></div>
<div class="gl" style="left:{L + 100 * W / MAX - 80:.0f}px">100 ms</div>
{bar(330, "Online, 100 ms ping", REAL_ADDED, "var(--blue)")}
{bar(600, "Puck Academy, set to 100 ms", SIM_ADDED, "var(--green)")}
<div class="fine">Extra delay from key press to your skater moving. Measured in Puck: a real server and client with 100 ms of network lag, vs Practice with the ping set to 100 ms. Median of 10 presses each.</div>{BRAND}""", f"""
.bn {{ position:absolute; left:{L}px; font:700 64px Inter; color:#fff; }}
.bar {{ position:absolute; left:{L}px; height:110px; border-radius:0 6px 6px 0; }}
.bv {{ position:absolute; font-size:170px; color:#fff; line-height:1; }} .bv small {{ font-size:90px; }}
.g {{ position:absolute; top:300px; height:560px; border-left:3px solid rgba(169,180,194,.25); }}
.gl {{ position:absolute; top:870px; width:160px; text-align:center; font:600 34px Inter; color:var(--dim); }}
.fine {{ position:absolute; left:72px; bottom:58px; width:1300px; font:500 24px/1.4 Inter; color:var(--dim); }}
""")


def icon_new():
    return f"""<!doctype html><html><head><meta charset="utf-8">{build.FONTS}<style>{build.BASE_CSS}
body {{ width:1024px; height:1024px; position:relative; background:url('../images/preview.jpg') 0 0/1024px 1024px; }}
.new {{ position:absolute; left:0; right:0; top:0; height:170px; background:var(--gold); display:flex; align-items:center; justify-content:center;
        box-shadow:0 8px 30px rgba(10,14,24,.35); }}
.new div {{ font-size:118px; color:var(--navy); }}
</style></head><body><div class="new"><div class="word">New: Ping practice</div></div></body></html>"""


def thumb_sheet(files):
    """What people actually see: gallery images at 300 px wide, the icon at the browse grid's ~230 px."""
    ims = [Image.open(os.path.join(OUT, f)).convert("RGB") for f in files]
    ims = [im.resize((230, 230) if im.width == im.height else (300, 169), Image.LANCZOS) for im in ims]
    sheet = Image.new("RGB", (sum(i.width for i in ims) + 20 * (len(ims) + 1), 230 + 40), (40, 44, 52))
    x = 20
    for im in ims:
        sheet.paste(im, (x, 20))
        x += im.width + 20
    return sheet


def main():
    os.makedirs(OUT, exist_ok=True)
    report = []
    for name, fn in [("ping-1-hook", hook), ("ping-2-tab", tab), ("ping-3-proof", proof)]:
        png = os.path.join(OUT, name + ".png")
        build.render(fn(), png, 1920, 1080)
        report.append((name + ".jpg", *build.to_jpeg(png, png[:-4] + ".jpg", build.GALLERY_LIMIT, build.GALLERY_SIZE)))
    png = os.path.join(OUT, "icon-ping.png")   # icon-new.jpg is goalie.py's now
    build.render(icon_new(), png, 1024, 1024)
    report.append(("icon-ping.jpg", *build.to_jpeg(png, png[:-4] + ".jpg")))
    for name, size, q in report:
        print(f"{name:18} {size/1024:5.0f} KB  (jpeg q{q})")
    sheet = os.environ.get("THUMBS")
    if sheet:
        thumb_sheet([r[0] for r in report]).save(sheet)
        print("thumbnail check:", sheet)


if __name__ == "__main__":
    sys.exit(main())
