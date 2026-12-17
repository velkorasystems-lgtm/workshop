"""Builds web/src/assets/bodies.json, the fold-out car diagrams used on work orders.

Each body type is drawn from its own measurements: top view in the middle, both sides folded out with the
wheels on the outer edge, the front view folded up and the rear view folded down. Every panel is a separate
closed shape with an id (fender_l, fdoor_r, bonnet ...) so it can be clicked and coloured.

Run from the repository root:  pip install shapely && python3 tools/car_diagrams.py
The panel ids must stay in step with PanelIds in src/Velkora.Workshop.Core/Services/JobQueries.cs.
"""
import json
import re
from pathlib import Path

from shapely.geometry import Point, Polygon, box
from shapely.ops import unary_union

L = 700

TYPES = {
    "sedan": dict(H=210, W=280, rw=46, uf=140, ur=560, vb=22, belt=121,
        prof=[(0, 30), (0, 92), (10, 104), (200, 118), (300, 200), (445, 205), (560, 128), (690, 124), (700, 112), (700, 34)],
        a=200, r1=300, gh=560, b=382, c=500,
        side=[("fender", 28, 212), ("fdoor", 212, 382), ("rdoor", 382, 500), ("quarter", 500, 674)],
        top=[("bonnet", 28, 200), ("windscreen", 200, 300), ("roof", 300, 445), ("rearglass", 445, 560), ("boot", 560, 674)]),
    "hatchback": dict(H=214, W=274, rw=44, uf=135, ur=575, vb=22, belt=124,
        prof=[(0, 30), (0, 95), (10, 107), (205, 122), (300, 203), (560, 206), (690, 165), (700, 140), (700, 34)],
        a=205, r1=300, gh=690, b=385, c=505,
        side=[("fender", 28, 215), ("fdoor", 215, 385), ("rdoor", 385, 505), ("quarter", 505, 674)],
        top=[("bonnet", 28, 205), ("windscreen", 205, 300), ("roof", 300, 560), ("rearglass", 560, 640), ("boot", 640, 674)]),
    "wagon": dict(H=214, W=280, rw=46, uf=140, ur=545, vb=22, belt=121,
        prof=[(0, 30), (0, 92), (10, 104), (195, 118), (290, 200), (630, 200), (690, 165), (700, 130), (700, 34)],
        a=195, r1=290, gh=690, b=372, c=490, qglass=True,
        side=[("fender", 28, 205), ("fdoor", 205, 372), ("rdoor", 372, 490), ("quarter", 490, 674)],
        top=[("bonnet", 28, 195), ("windscreen", 195, 290), ("roof", 290, 610), ("rearglass", 610, 655), ("boot", 655, 674)]),
    "suv": dict(H=245, W=290, rw=52, uf=140, ur=565, vb=30, belt=151,
        prof=[(0, 38), (0, 115), (12, 130), (205, 148), (285, 235), (600, 238), (690, 200), (700, 160), (700, 42)],
        a=205, r1=285, gh=690, b=385, c=505, qglass=True,
        side=[("fender", 28, 215), ("fdoor", 215, 385), ("rdoor", 385, 505), ("quarter", 505, 674)],
        top=[("bonnet", 28, 205), ("windscreen", 205, 285), ("roof", 285, 595), ("rearglass", 595, 648), ("boot", 648, 674)]),
    "kei": dict(H=262, W=262, rw=40, uf=112, ur=592, vb=22, belt=134,
        prof=[(0, 28), (0, 105), (10, 118), (130, 130), (215, 250), (652, 252), (692, 238), (700, 200), (700, 32)],
        a=130, r1=215, gh=692, b=360, c=540, qglass=True,
        side=[("fender", 28, 140), ("fdoor", 140, 360), ("rdoor", 360, 540), ("quarter", 540, 674)],
        top=[("bonnet", 28, 130), ("windscreen", 130, 215), ("roof", 215, 640), ("rearglass", 640, 660), ("boot", 660, 674)]),
    "van": dict(H=276, W=290, rw=44, uf=95, ur=565, vb=24, belt=162,
        prof=[(0, 30), (0, 120), (8, 140), (52, 160), (140, 268), (688, 270), (700, 252), (700, 32)],
        a=60, r1=140, gh=700, b=250, c=470, qglass=True,
        side=[("fender", 28, 100), ("fdoor", 100, 250), ("rdoor", 250, 470), ("quarter", 470, 674)],
        top=[("bonnet", 28, 52), ("windscreen", 52, 140), ("roof", 140, 662), ("rearglass", 662, 668), ("boot", 668, 674)]),
    "doublecab": dict(H=246, W=290, rw=52, uf=135, ur=560, vb=34, belt=151,
        prof=[(0, 40), (0, 115), (12, 130), (190, 145), (275, 238), (430, 240), (440, 228), (446, 152), (690, 152), (700, 140), (700, 44)],
        a=190, r1=275, gh=446, b=330, c=440,
        side=[("fender", 28, 200), ("fdoor", 200, 330), ("rdoor", 330, 446), ("quarter", 446, 674)],
        top=[("bonnet", 28, 190), ("windscreen", 190, 275), ("roof", 275, 430), ("rearglass", 430, 446), ("boot", 446, 674)]),
}

INK = "#2A3139"
GLASS = "#EDF2F6"


def path_of(geom, tx):
    polys = [geom] if geom.geom_type == "Polygon" else list(getattr(geom, "geoms", []))
    d = ""
    for p in polys:
        if p.is_empty or p.geom_type != "Polygon":
            continue
        for ring in [p.exterior] + list(p.interiors):
            pts = [tx(x, y) for x, y in ring.coords]
            d += "M" + " L".join(f"{x:.1f},{y:.1f}" for x, y in pts) + "Z "
    return d.strip()


def build(kind):
    t = TYPES[kind]
    H, W, rw, vb, belt = t["H"], t["W"], t["rw"], t["vb"], t["belt"]
    g = 26
    X0, XC = 0, H + g
    X1 = XC + W + g
    Y0 = H + g
    width, height = X1 + H, Y0 + L + g + H
    els = []

    def panel(geom, pid, tx, glass=False, r=0):
        if geom.is_empty:
            return
        if r:
            geom = geom.buffer(-r, join_style=1).buffer(r, join_style=1)
        el = {"d": path_of(geom, tx), "p": pid}
        if glass:
            el["g"] = 1
        els.append(el)

    def deco(geom, tx, fill="none", sw=1.2):
        el = {"d": path_of(geom, tx), "f": fill}
        if sw != 1.2:
            el["w"] = sw
        els.append(el)

    # Sides
    prof = Polygon(t["prof"]).buffer(-12, join_style=1).buffer(12, join_style=1).buffer(6, join_style=1).buffer(-6, join_style=1)
    gh = prof.intersection(box(t["a"], belt, t["gh"], H + 5))
    arches = unary_union([Point(t["uf"], rw).buffer(rw + 7), Point(t["ur"], rw).buffer(rw + 7)])
    lower = prof.difference(gh).difference(arches)
    a, r1, b, c = t["a"], t["r1"], t["b"], t["c"]
    apil = gh.intersection(Polygon([(a - 3, belt - 1), (a + 20, belt - 1), (r1 + 20, H + 6), (r1 - 3, H + 6)]))
    bpil = gh.intersection(box(b - 7, belt - 1, b + 7, H + 6))
    rest = gh.difference(apil).difference(bpil)
    win_f = rest.intersection(box(a, belt, b, H + 6)).buffer(-8, join_style=2).buffer(3, join_style=1)
    win_r = rest.intersection(box(b, belt, c - 4, H + 6)).buffer(-8, join_style=2).buffer(3, join_style=1)
    win_q = None
    if t.get("qglass"):
        qg = rest.intersection(box(c + 4, belt, t["gh"] - 30, H + 6)).buffer(-8, join_style=2).buffer(3, join_style=1)
        win_q = qg if not qg.is_empty and qg.area > 200 else None
    cpil = rest.intersection(box(c - 4, belt - 1, t["gh"] + 5, H + 6))
    if win_q is not None:
        cpil = cpil.difference(win_q.buffer(5, join_style=2))

    for side in ("l", "r"):
        tx = (lambda u, v: (X0 + v, Y0 + u)) if side == "l" else (lambda u, v: (X1 + H - v, Y0 + u))
        panel(lower.intersection(box(-5, -5, 28, H)), "fbumper", tx)
        panel(lower.intersection(box(674, -5, 705, H)), "rbumper", tx)
        for pid, u1, u2 in t["side"]:
            panel(lower.intersection(box(u1, -5, u2, H)), f"{pid}_{side}", tx)
        deco(gh, tx, fill="#FFFFFF")
        panel(apil, f"apillar_{side}", tx)
        panel(bpil, f"bpillar_{side}", tx)
        if not cpil.is_empty:
            panel(cpil, f"cpillar_{side}", tx)
        panel(win_f, f"fwindow_{side}", tx, glass=True)
        panel(win_r, f"rwindow_{side}", tx, glass=True)
        if win_q is not None:
            deco(win_q, tx, fill=GLASS)
        for uc in (t["uf"], t["ur"]):
            deco(Point(uc, rw).buffer(rw, 32), tx, fill="#FFFFFF", sw=1.6)
            deco(Point(uc, rw).buffer(rw * 0.6, 32), tx, fill="#FFFFFF", sw=1.1)
        for uu in (b - 34, c - 30):
            deco(box(uu, belt - 16, uu + 18, belt - 11), tx, fill=INK, sw=0.5)

    # Top view
    hw = W / 2
    outline = Polygon([(-hw + 30, 0), (hw - 30, 0), (hw, 34), (hw, L - 30), (hw - 26, L), (-hw + 26, L), (-hw, L - 30), (-hw, 34)]).buffer(-14, join_style=1).buffer(14, join_style=1)
    tg = W * 0.14
    tops = {p: (y1, y2) for p, y1, y2 in t["top"]}

    def edge(y, bulge, half):
        n = 24
        return [(-half + 2 * half * k / n, y - bulge * (1 - ((-half + 2 * half * k / n) / half) ** 2)) for k in range(n + 1)]

    def band(y1, w1, b1, y2, w2, b2):
        return Polygon(edge(y1, b1, w1) + edge(y2, b2, w2)[::-1]).buffer(0)

    yb, ya = tops["bonnet"]
    yw, yr, yg, yt = tops["windscreen"][1], tops["roof"][1], tops["rearglass"][1], tops["boot"][1]
    wb, wc = hw - 22, hw - tg
    centre = {
        "bonnet": band(yb + 6, wb, 10, ya, wb, 16), "windscreen": band(ya, wb, 16, yw, wc, 14), "roof": band(yw, wc, 14, yr, wc, 10),
        "rearglass": band(yr, wc, 10, yg, wb - 4, 12), "boot": band(yg, wb - 4, 12, yt - 2, wb - 4, 6),
    }
    centre = {k: v.intersection(outline) for k, v in centre.items()}
    tcx = lambda x, y: (XC + hw + x, Y0 + y)
    fb = outline.intersection(Polygon(edge(-40, 0, hw + 10) + edge(30, 8, hw + 10)[::-1]))
    rb = outline.intersection(Polygon(edge(672, -6, hw + 10) + edge(L + 40, 0, hw + 10)[::-1]))
    panel(fb, "fbumper", tcx)
    panel(rb, "rbumper", tcx)
    strips = outline.difference(fb).difference(rb).difference(unary_union(list(centre.values())))
    for side, xs in (("l", (-hw - 5, 0)), ("r", (0, hw + 5))):
        half = strips.intersection(box(xs[0], 0, xs[1], L))
        for pid, u1, u2 in t["side"]:
            panel(half.intersection(box(-hw - 5, u1, hw + 5, u2)), f"{pid}_{side}", tcx)
    for pid, geom in centre.items():
        panel(geom, pid, tcx, glass=pid in ("windscreen", "rearglass"))
    if kind == "doublecab":
        deco(box(-hw + 36, tops["boot"][0] + 10, hw - 36, tops["boot"][1] - 12), tcx)
    for s in (-1, 1):
        mx = s * (hw - 1)
        deco(Polygon([(mx, ya + 4), (mx + s * 18, ya), (mx + s * 20, ya + 16), (mx, ya + 22)]).buffer(2, join_style=1), tcx, fill="#FFFFFF")

    # Front view (folded up, ground at the top) and rear view (folded down)
    hood_v = t["prof"][2][1]
    cowl = [p for p in t["prof"] if p[0] == a]
    cowl_v = cowl[0][1] if cowl else belt - 4
    for view in ("front", "rear"):
        ftx = (lambda x, v: (XC + hw + x, v)) if view == "front" else (lambda x, v: (XC + hw + x, Y0 + L + g + H - v))
        for s in (-1, 1):
            deco(box(s * (hw - 30) - 17, 0, s * (hw - 30) + 17, vb + 30).buffer(-5, join_style=1).buffer(5, join_style=1), ftx, fill="#FFFFFF", sw=1.4)
        if view == "front":
            hb = hood_v * 0.62
            panel(box(-hw, vb, hw, hb), "fbumper", ftx, r=6)
            for s, side in ((-1, "l"), (1, "r")):
                x_in, x_out = s * (hw - 74), s * (hw - 4)
                panel(box(min(x_in, x_out), hb, max(x_in, x_out), hood_v), f"headlamp_{side}", ftx, glass=True, r=6)
            panel(box(-hw + 74, hb, hw - 74, hood_v), "grille", ftx, r=4)
            deco(box(-hw + 90, hb + 6, hw - 90, hood_v - 6), ftx)
            top_lo = max(cowl_v, hood_v + 14)
            panel(Polygon([(-hw + 2, hood_v), (hw - 2, hood_v), (hw - 12, top_lo), (-hw + 12, top_lo)]), "bonnet", ftx)
            panel(Polygon([(-hw + 14, top_lo), (hw - 14, top_lo), (hw - tg + 4, H - 6), (-hw + tg - 4, H - 6)]), "windscreen", ftx, glass=True)
            panel(box(-hw + tg - 4, H - 6, hw - tg + 4, H), "roof", ftx)
            for s in (-1, 1):
                deco(Polygon([(s * hw, top_lo), (s * (hw + 16), top_lo + 4), (s * (hw + 16), top_lo + 22), (s * hw, top_lo + 20)]), ftx, fill="#FFFFFF")
        else:
            rb_top = t["prof"][-1][1] + 10
            panel(box(-hw, vb, hw, rb_top), "rbumper", ftx, r=6)
            deck = max(belt - 6, rb_top + 20)
            if kind == "doublecab":
                panel(box(-hw + 6, rb_top, hw - 6, deck), "boot", ftx, r=5)
                deco(Polygon([(-hw + tg - 10, deck), (hw - tg + 10, deck), (hw - tg + 4, H), (-hw + tg - 4, H)]), ftx)
                panel(Polygon([(-hw + tg, deck + 20), (hw - tg, deck + 20), (hw - tg - 6, H - 8), (-hw + tg + 6, H - 8)]), "rearglass", ftx, glass=True)
                panel(box(-hw + tg + 6, H - 8, hw - tg - 6, H), "roof", ftx)
            else:
                sedan = kind == "sedan"
                lid = [(-hw + 4, rb_top), (hw - 4, rb_top), (hw - 10, deck), (-hw + 10, deck)] if sedan else \
                      [(-hw + 4, rb_top), (hw - 4, rb_top), (hw - 12, belt + 6), (-hw + 12, belt + 6)]
                panel(Polygon(lid), "boot", ftx, r=5)
                gl_lo = deck + 12 if sedan else belt + 6
                panel(Polygon([(-hw + 16, gl_lo), (hw - 16, gl_lo), (hw - tg, H - 8), (-hw + tg, H - 8)]), "rearglass", ftx, glass=True)
                panel(box(-hw + tg, H - 8, hw - tg, H), "roof", ftx)
            for s, side in ((-1, "l"), (1, "r")):
                x_in, x_out = s * (hw - 52), s * (hw - 4)
                panel(box(min(x_in, x_out), rb_top + 6, max(x_in, x_out), min(rb_top + 46, deck - 4)), f"taillamp_{side}", ftx, glass=True, r=5)
            deco(box(-34, rb_top + 14, 34, rb_top + 34), ftx, fill="#FFFFFF")

    pad, left = 20, 90
    labels = [
        {"x": X0 + H / 2, "y": Y0 - 8, "t": "Left (LH)", "a": "middle"},
        {"x": X1 + H / 2, "y": Y0 - 8, "t": "Right (RH)", "a": "middle"},
        {"x": XC - 8, "y": H / 2, "t": "Front", "a": "end"},
        {"x": XC - 8, "y": Y0 + L + g + H / 2, "t": "Rear", "a": "end"},
    ]
    return {"viewBox": f"{-pad - left} {-pad} {width + 2 * pad + left} {height + 2 * pad}", "els": els, "labels": labels}


if __name__ == "__main__":
    out = {k: build(k) for k in TYPES}
    target = Path(__file__).resolve().parent.parent / "web/src/assets/bodies.json"
    target.write_text(json.dumps(out, separators=(",", ":")))
    ids = sorted({e["p"] for b in out.values() for e in b["els"] if "p" in e})
    print(f"Wrote {target} with {len(out)} body types and panels: {', '.join(ids)}")
