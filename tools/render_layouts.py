"""Render docs/drills.png from the layout dump the in-game self-test writes (PUCKCONTROL_DUMP)."""
import json, sys
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import FancyBboxPatch, Rectangle, Circle

src, out = sys.argv[1], sys.argv[2]
drills = json.load(open(src))
BG, ICE, LINE, CONE, GATE, LANE, START, PATH, NET = "#0f1115", "#e9eef3", "#c9d3dd", "#ff7a1a", "#1fbf5a", "#3d8bff", "#3d8bff", "#7a8794", "#d23b3b"

fig, axes = plt.subplots(1, 9, figsize=(22, 6.4), facecolor=BG)
for i, (ax, d) in enumerate(zip(axes, drills)):
    hx, hz = d["rink"]; s = 1 if d["netOut"][1] > 0 else -1   # target net at the top
    P = lambda v: (v[0] * s, v[1] * s)
    ax.set_facecolor(BG); ax.set_aspect("equal"); ax.axis("off")
    ax.add_patch(FancyBboxPatch((-hx, -hz), 2 * hx, 2 * hz, boxstyle="round,pad=0,rounding_size=8", fc=ICE, ec=LINE, lw=1.5))
    mz = abs(d["mouth"][1])
    for z in (-mz, mz): ax.plot([-hx + 2, hx - 2], [z, z], color="#e58c8c", lw=0.8)
    ax.plot([-hx, hx], [0, 0], color="#e58c8c", lw=1.2)
    nh = d["netHalf"]
    for z, k in ((mz, 1), (-mz, -1)): ax.add_patch(Rectangle((-nh, z), 2 * nh, 1.1 * k, fc=NET if k == 1 else "#b9c2cc", ec="none"))
    if d["lane"]:
        a, b, w = P(d["lane"][0]), P(d["lane"][1]), d["lane"][2]
        for o in (-w, w): ax.plot([a[0] + o, b[0] + o], [a[1], b[1]], color=LANE, lw=1.6)
    pts = [P(d["start"])] + [((P(g[0])[0] + P(g[1])[0]) / 2, (P(g[0])[1] + P(g[1])[1]) / 2) for g in d["gates"]]
    if d["net"]: pts.append((0, mz - 1.5)); pts.append((0, mz + 0.3))
    ax.plot([p[0] for p in pts], [p[1] for p in pts], color=PATH, lw=1, ls=(0, (3, 2)))
    for g in d["gates"]:
        a, b = P(g[0]), P(g[1]); ax.plot([a[0], b[0]], [a[1], b[1]], color=GATE, lw=2.2, solid_capstyle="round")
    for c in d["cones"]: ax.add_patch(Circle(P(c), 0.9, fc=CONE, ec="none", zorder=5))
    st, fc = P(d["start"]), P(d["facing"])
    ax.add_patch(Circle(st, 1.1, fc=START, ec="white", lw=1, zorder=6))
    ax.annotate("", xy=(st[0] + fc[0] * 5, st[1] + fc[1] * 5), xytext=st, arrowprops=dict(arrowstyle="-|>", color=START, lw=1.8), zorder=6)
    ax.set_xlim(-hx - 1, hx + 1); ax.set_ylim(-hz - 1, hz + 1)
    extra = f"  ·  {d['dribbles']} dribbles" if d["dribbles"] else ""
    ax.set_title(f"{i + 1}  {d['name']}", color="white", fontsize=12, fontweight="bold", pad=18)
    ax.text(0, hz + 2.5, f"gold {d['gold']:.0f}s · silver {d['silver']:.0f}s{extra}", color="#9aa6b2", fontsize=8.5, ha="center")
fig.text(0.5, 0.02, "blue dot = start (arrow = facing)   green = gates, in order   orange = cones   blue lines = lane   red = target net   dashed = rough line",
         color="#9aa6b2", ha="center", fontsize=10)
plt.subplots_adjust(left=0.01, right=0.99, top=0.86, bottom=0.07, wspace=0.08)
plt.savefig(out, dpi=110, facecolor=BG)
print("wrote", out)
