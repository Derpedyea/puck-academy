"""AI goalie graphics for the Steam page, in the gallery's style (build.py, ping.py).
Needs workshop/raw/goalie-hero.png (a save from tools/film-goalie.sh run with PUCKCONTROL_CAPTURE_SCALE=2,
cropped to 1920x1080) and goalie-menu.png (PUCKCONTROL_CAPTURE_ONLY=goalie at PUCKCONTROL_CAPTURE_SCALE=2,
3840x2160). Writes workshop/extra/goalie-*.jpg and icon-new.jpg.
Run: python3 -I tools/graphics/goalie.py      THUMBS=<png> also writes a thumbnail-size check sheet
Same rules as ping.py: one short headline, readable at ~300 px; the tab shot has no overlay.
  1-hook   a butterfly save on a one-timer, headline + BETA tag (the menu says BETA too)
  2-tab    the FREE SKATE tab with AI GOALIE set to HARD, cropped and enlarged
  icon-new the square Workshop icon with a NEW banner
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build  # noqa: E402
from ping import BRAND, OUT, page, thumb_sheet  # noqa: E402


def hook():
    return page(f"""
<div style="position:absolute;inset:0;background:url('goalie-hero.png') center/cover"></div>
<div style="position:absolute;left:0;right:0;bottom:0;height:560px;background:linear-gradient(180deg,rgba(10,14,24,0),rgba(10,14,24,.95) 60%)"></div>
<h1 class="word" style="position:absolute;left:72px;bottom:56px;font-size:168px">Shoot on an<br><em>AI goalie</em><span class="beta">BETA</span></h1>{BRAND}""", """
.beta { display:inline-block; vertical-align:middle; margin-left:28px; padding:2px 18px; border:5px solid var(--dim);
        font:800 58px Inter; font-style:normal; letter-spacing:2px; color:var(--dim); line-height:1.15; }
""")


def tab():
    # the 4K capture (scale 2): the menu panel is x 676-3164, y 264-1896; crop to it and fill the height
    px, py, pw, ph = 676, 264, 2488, 1632
    k = 1000 / ph
    w = pw * k
    return page(f"""<div style="position:absolute;left:{(1920 - w) / 2:.0f}px;top:40px;width:{w:.0f}px;height:1000px;border-radius:12px;
  background:url('goalie-menu.png') {-px * k:.1f}px {-py * k:.1f}px / {3840 * k:.1f}px auto no-repeat;box-shadow:0 24px 80px rgba(0,0,0,.6)"></div>""")


def icon_new():
    return f"""<!doctype html><html><head><meta charset="utf-8">{build.FONTS}<style>{build.BASE_CSS}
body {{ width:1024px; height:1024px; position:relative; background:url('../images/preview.jpg') 0 0/1024px 1024px; }}
.new {{ position:absolute; left:0; right:0; top:0; height:170px; background:var(--gold); display:flex; align-items:center; justify-content:center;
        box-shadow:0 8px 30px rgba(10,14,24,.35); }}
.new div {{ font-size:118px; color:var(--navy); }}
</style></head><body><div class="new"><div class="word">New: AI goalies</div></div></body></html>"""


def main():
    os.makedirs(OUT, exist_ok=True)
    report = []
    for name, fn in [("goalie-1-hook", hook), ("goalie-2-tab", tab)]:
        png = os.path.join(OUT, name + ".png")
        build.render(fn(), png, 1920, 1080)
        report.append((name + ".jpg", *build.to_jpeg(png, png[:-4] + ".jpg", build.GALLERY_LIMIT, build.GALLERY_SIZE)))
    png = os.path.join(OUT, "icon-new.png")
    build.render(icon_new(), png, 1024, 1024)
    report.append(("icon-new.jpg", *build.to_jpeg(png, png[:-4] + ".jpg", build.GALLERY_LIMIT)))
    for name, size, q in report:
        print(f"{name:18} {size/1024:5.0f} KB  (jpeg q{q})")
    sheet = os.environ.get("THUMBS")
    if sheet:
        thumb_sheet([r[0] for r in report]).save(sheet)
        print("thumbnail check:", sheet)


if __name__ == "__main__":
    sys.exit(main())
