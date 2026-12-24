"""Kaplica kit, batch 2, parts 17-27: seven walk-in places and four solid obstacles.

blender -b --factory-startup -P Tools/Art/kaplica_more_opus.py [-- key ...]
With keys given, only those are built and no FBX is written (quick look).
"""

import copy
import math
import sys
import tempfile
from pathlib import Path

sys.dont_write_bytecode = True

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, str(Path(__file__).resolve().parent))
import kaplica_buildings as B  # noqa: E402
import kaplica_props as P  # noqa: E402
from kaplica_buildings import H, V, Z, beam, box, r, rect, rnd, stones, tile  # noqa: E402

THEME = P.THEME
FAR = '--far' in sys.argv         # quick look from the north-east
B.COLORS.update(P.COLORS)          # adds water and towel to the building palette
B.NAMES[:] = list(B.COLORS)
# Icicles from snow_cap would otherwise reach 2.24 m, into the 2.3 m door clearance.
B.lip.__defaults__ = (*B.lip.__defaults__[:-1], 2.32)


# ---------------------------------------------------------------- small pieces

def absorb(m, part):
    """Move a props-style Part into a buildings-style Mesh; jitter never leaves the footprint."""
    part.bm.verts.index_update()
    base = len(m.v)
    for v in part.bm.verts:
        x, y, z = v.co
        if z < 2.2:
            x, y = (max(-w / 2, min(w / 2, c)) for c, w in zip((x, y), m.size))
        m.v.append(V(x, y, max(0, z)))
    for f in part.bm.faces:
        m.f.append(tuple(base + v.index for v in f.verts))
        m.m.append(B.NAMES.index(P.MATS[f.material_index]))
    part.bm.free()


def shifted(s, d):
    """The same side with its face moved d metres outwards."""
    s = copy.copy(s)
    s.o = s.o + s.n * d
    return s


def back(s):
    """The inner face of a 1 m thick wall, seen as a side of its own."""
    s = shifted(s, -1)
    s.n = -s.n
    return s


def frost(m, poly, at, n, th=0.14, step=0.4, rag=0.13, cham=0.07):
    """Ragged thick snow patch on a plane; poly is convex, at maps it into the world."""
    c = [sum(p[k] for p in poly) / len(poly) for k in (0, 1)]
    pts = []
    for a, b in zip(poly, poly[1:] + poly[:1]):
        k = max(1, round(math.dist(a, b) / step))
        for i in range(k):
            q = [a[j] + (b[j] - a[j]) * i / k for j in (0, 1)]
            far = math.dist(q, c) or 1
            pull = (r(.45, 1) if (len(pts) % 2) else r(0, .25)) * rag / far
            pts.append(at(*(q[j] + (c[j] - q[j]) * min(.6, pull) for j in (0, 1))))
    tile(m, pts, n, th, "snow", gap=0, cham=cham, apex=th * .4)


def level(z):
    return lambda x, y: V(x, y, z)


def hat(m, x0, x1, y0, y1, z, h=0.32):
    """Pointed snow hat on a post or pillar."""
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    ring = [V(x, y, 0) for x, y in ((x0, y0), (cx, y0), (x1, y0), (x1, cy), (x1, y1), (cx, y1), (x0, y1), (x0, cy))]
    k, rows = len(ring), []
    for scale, low, high in ((1.0, z - .16, z - .04), (1.07, z + .03, z + .07), (.8, z + h * .5, z + h * .62)):
        rows += [V(cx + (p.x - cx) * scale, cy + (p.y - cy) * scale, r(low, high)) for p in ring]
    m.add(rows + [V(cx + r(-.06, .06), cy + r(-.06, .06), z + h)],
          [tuple(range(k))] + [(j * k + i, j * k + (i + 1) % k, (j + 1) * k + (i + 1) % k, (j + 1) * k + i)
                               for j in range(2) for i in range(k)]
          + [(2 * k + i, 2 * k + (i + 1) % k, 3 * k) for i in range(k)], "snow")


def icicle(m, p, length, rad=0.045):
    p = Vector(p)
    ring = [p + V(math.cos(a), math.sin(a), 0) * rad for a in (0.3, 1.87, 3.44, 5.01)]
    m.add(ring + [p - Z * length], [(0, 1, 2, 3)] + [(k, (k + 1) % 4, 4) for k in range(4)], "ice")


def pave(m, x0, x1, y0, y1, mat="stone", size=1.0, lift=0.0):
    """Floor finish 2 cm thick: flat enough to walk over anywhere."""
    dark = "stone_dark" if mat == "stone" else "timber_dark"
    z = .004 + lift
    m.add([V(x0, y0, z), V(x1, y0, z), V(x1, y1, z), V(x0, y1, z)], [(0, 1, 2, 3)], dark, ref=V(0, 0, -1))
    if mat == "stone":
        stones(m, rect(x0, x1, y0, y1), level(z), Z, size, .016, 0)
    else:
        B.planks(m, rect(x0, x1, y0, y1), level(z), Z, .5, .016, vertical=False)


def slabs(m, x0, x1, y0, y1, w=1.3, d=.9):
    """Rectangular paving in staggered rows."""
    m.add([V(x0, y0, .004), V(x1, y0, .004), V(x1, y1, .004), V(x0, y1, .004)], [(0, 1, 2, 3)], "stone_dark", ref=V(0, 0, -1))
    rows = round((y1 - y0) / d)
    for j in range(rows):
        k = round((x1 - x0) / w)
        cuts = [x0] + [x0 + (x1 - x0) * (i + (.5 if j % 2 else 0) + r(-.12, .12)) / k for i in range(0 if j % 2 else 1, k)] + [x1]
        for a, b in zip(cuts, cuts[1:]):
            tile(m, [V(x, y, .004) for x, y in rect(a, b, y0 + (y1 - y0) * j / rows, y0 + (y1 - y0) * (j + 1) / rows)], Z, .016,
                 "stone" if rnd.random() < .86 else "stone_dark", .014, .02)


def threshold(m, s, g):
    for i in range(3):
        tile(m, [s.p(a, .003, d) for a, d in rect(g + i * 2 / 3, g + (i + 1) * 2 / 3, -1, -.02)], Z, .016, "stone")


# ---------------------------------------------------------------- timber framed walls

def runs(a, b, gaps):
    edges = [a]
    for g in sorted(g for g in gaps if a <= g and g + 2 <= b):
        edges += [g, g + 2]
    edges.append(b)
    return [(p, q) for p, q in zip(edges[::2], edges[1::2]) if q - p > .05]


def core(m, s, a, b, gaps, d=(-.2, -.8)):
    for x0, x1 in runs(a, b, gaps):
        s.box(m, (x0, x1), (0, H - .02), d, "timber_dark", 0)
    for g in gaps:
        s.box(m, (g - .05, g + 2.05), (2.3, H - .025), d, "timber_dark", 0)
        threshold(m, s, g)


def face(m, s, a, b, gaps=(), skin="plaster", foot=.3, windows=(), bay=1.9, snow=True, brace=True, w=.95, block=1.2, bev=.03):
    """Dress one face of a wall: footing, posts, panels, braces, windows, door frames, plate."""
    turn, bev = 0, bev if snow else 0        # room sides are only seen from above, so they stay plain
    for x0, x1 in runs(a, b, gaps):
        if foot > .6:
            stones(m, rect(x0, x1, 0, foot), s.on(-.18), s.n, .5)
        elif foot:
            k = max(1, round((x1 - x0) / block)) if snow else 1
            for i in range(k):
                s.box(m, (x0 + (x1 - x0) * i / k, x0 + (x1 - x0) * (i + 1) / k - .015), (0, foot + r(-.02, .02)),
                      (0, -.25), "stone" if rnd.random() < .75 else "stone_dark", bev, .015)
        if snow:
            B.drift(m, s, x0 + .04, x1 - .04, 0 if foot > .6 else foot - .03, .24 if foot > .6 else .15, .2)
        doors = [any(abs(x - q) < .01 for g in gaps for q in (g, g + 2)) for x in (x0, x1)]
        wide = [.28 if d else .22 for d in doors]
        k = max(1, math.ceil((x1 - x0) / bay - .2))
        inner = [x0 + (x1 - x0) * i / k for i in range(1, k)]
        inner = [x for x in inner if all(abs(x - c) > w / 2 + .3 for c in windows)]
        posts = [(x0, x0 + wide[0], doors[0]), *((x - .11, x + .11, False) for x in inner), (x1 - wide[1], x1, doors[1])]
        if x1 - x0 < .5:
            posts = [(x0, x1, True)]
        for p0, p1, door in posts:
            s.box(m, (p0, p1), (.24 if door else foot - .02, 2.3), (-.02, -.25), "timber", bev)
            if door:
                s.box(m, (p0, p1), (0, .26), (0, -.27), "stone", 0)
        if foot > .6:
            s.box(m, (x0, x1), (foot - .04, foot + .16), (-.03, -.25), "timber", .03)
        s.box(m, (x0, x1), (2.26, H), (-.03, -.28), "timber", 0)
        lo = foot + (.12 if foot > .6 else -.02)
        for (_, p0, _), (p1, _, _) in zip(posts, posts[1:]):
            poly = rect(p0 - .02, p1 + .02, lo, 2.28)
            if skin == "plaster":
                tile(m, [s.p(x, z, -.2) for x, z in poly], s.n, .045, "cloth", 0, .03, .014)
            else:
                B.planks(m, poly, s.on(-.2), s.n, .3 if skin == "boards" else .4 if snow else .6, .05, vertical=skin != "boards")
            if brace and p1 - p0 > .6 and not any(p0 < c < p1 for c in windows):
                x, y = (p0, p1) if turn % 2 else (p1, p0)
                beam(m, s.p(x, lo + .08, -.12), s.p(y, 2.24, -.12), .1, .17, "timber", 0,
                     up=s.n.cross(Z) + Z * .01)
                turn += 1
    for c in windows:
        top = 2.08
        low = max(1.02, foot + .3)
        B.window(m, s, c, low, w - .3, top - low)
    for g in gaps:
        if a <= g and g + 2 <= b:
            s.box(m, (g - .38, g + 2.38), (2.3, H + .02), (.03, -.27), "timber", bev)


def corner_posts(m, W, D):
    for sx in (-1, 1):
        for sy in (-1, 1):
            x, y = sx * W / 2, sy * D / 2
            box(m, (x, y, 0), (x - sx * .5, y - sy * .5, .4), "stone", .05, .02)
            box(m, (x - sx * .03, y - sy * .03, .36), (x - sx * .45, y - sy * .45, H), "timber", .045)
            box(m, (x - sx * .2, y - sy * .2, 0), (x - sx * .8, y - sy * .8, H - .03), "timber_dark", 0)


def corner_fill(m, x, y, sx, sy):
    """Post closing the notch where two recessed faces meet at (x, y)."""
    box(m, (x, y, 0), (x + sx * .22, y + sy * .22, H - .01), "timber", 0)


def ring(m, W, D, doors, corner=.45, inside="planks", windows={}, **look):
    """Four framed walls, 1 m thick. Returns the sides by name."""
    sides = {}
    for name in "NESW":
        s = sides[name] = B.Side(name, W, D)
        s.gaps = [s.door(o) for o in doors.get(name, ())]
        core(m, s, *((.2 if s.ns else .8) * k - s.half * k for k in (1, -1)), s.gaps)
        face(m, s, corner - s.half, s.half - corner, s.gaps, windows=windows.get(name, ()), **look)
        if inside:
            face(m, back(s), 1 - s.half, s.half - 1, s.gaps, inside, .12, snow=False, brace=False)
    for sx in (-1, 1):
        for sy in (-1, 1):
            corner_fill(m, sx * (W / 2 - 1), sy * (D / 2 - 1), sx, sy)
    return sides


def pediment(m, T, hw, S, t, edge, zb, zr, tan, skin="planks", tie=.28, king=True, struts=0.0, fascia=.32):
    """Gable triangle in planks, plaster or left open, with its timbers and the rakes at the roof edge."""
    sg = 1 if edge > t else -1
    n = (T(0, sg, 0) - T(0, 0, 0)).normalized()
    under = zr - .14
    side = max(zb, under - tan * hw)
    poly = [(-hw, zb), (hw, zb), (hw, side), (0, under), (-hw, side)]
    if skin:
        k = 5
        m.add([T(a, t - d * sg, z) for d in (.3, .04) for a, z in poly],
              [tuple(range(k)), tuple(reversed(range(k, 2 * k)))]
              + [((i + 1) % k, i, k + i, k + (i + 1) % k) for i in range(k)], "timber_dark")
        at = lambda a, z: T(a, t - .04 * sg, z)  # noqa: E731
        if skin == "plaster":
            for x in (-1, 1):
                half = B.clip(poly, 0, 0, -x, 0)
                tile(m, [at(*q) for q in half], n, .045, "cloth", 0, .03, .02)
        else:
            B.planks(m, poly, at, n, .46)
    d = t + .06 * sg
    if tie:
        beam(m, T(-hw - .06, d, zb + tie / 2), T(hw + .06, d, zb + tie / 2), .22, tie, bev=.035)
    if king:
        beam(m, T(0, d, zb + .1), T(0, d, under - .05), .2, .22)
    if struts:
        for x in (-1, 1):
            beam(m, T(x * struts, d, zb + .15), T(x * .12, d, under - .35), .15, .17, bev=0)
    z0 = under - fascia * .45
    for x in (-1, 1):
        beam(m, T(-x * .05, edge - .1 * sg, z0), T(x * (S + .03), edge - .1 * sg, z0 - tan * S), .18, fascia, bev=.035)
    beam(m, T(0, t - .2 * sg, zr - .42), T(0, edge + .08 * sg, zr - .42), .3, .3, "timber_dark", 0)


# ---------------------------------------------------------------- 17 han

def han(m, roof):
    """L of two rooms (north and east wing) and two plain walls round an open courtyard."""
    W, D = 11, 14
    sides = {}
    outer = {"S": [2, 7], "W": [8], "N": [2], "E": [8]}
    glass = {"S": [], "W": [.6, -4.6], "N": [1.9], "E": [2.2]}
    for name in "NESW":
        s = sides[name] = B.Side(name, W, D)
        s.gaps = [s.door(o) for o in outer[name]]
        core(m, s, *((.2 if s.ns else .8) * k - s.half * k for k in (1, -1)), s.gaps)
        face(m, s, .5 - s.half, s.half - .5, s.gaps, windows=glass[name], foot=.42, block=2.2)
    B.quoins(m, W, D, (.6, .48, .5, .44, .48))
    # The two walls between the rooms and the courtyard; their fronts look into it.
    north, east = B.Side("S", W, D), B.Side("W", W, D)
    north.o, east.o = V(0, 2, 0), V(.5, 0, 0)
    core(m, north, -4.8, .7, [-3.0])
    core(m, east, -6.2, 2.8, [-2.0])
    face(m, north, -4.5, .5, [-3.0], windows=[-.1], foot=.3, block=2)
    face(m, east, -6, 2, [-2.0], windows=[-4.2, 1.0], foot=.3, block=2)
    face(m, back(north), -4.5, 1.2, [-3.0], "planks", .12, snow=False, brace=False)
    face(m, back(east), -6, 3, [-2.0], "planks", .12, snow=False, brace=False)
    for name, spans in (("S", ((-4.5, .5, "plaster"), (1.5, 4.5, "planks"))), ("W", ((-6, 2, "plaster"), (3, 6, "planks"))),
                        ("N", ((-4.5, 4.5, "planks"),)), ("E", ((-6, 6, "planks"),))):
        s = sides[name]
        for a, b, skin in spans:
            yard = skin == "plaster"
            face(m, back(s), a, b, s.gaps, skin, .3 if yard else .12, snow=yard, brace=yard, block=2.4, bev=0)
    for x, y, sx, sy in ((-4.5, -6, -1, -1), (.5, -6, 1, -1), (.5, 2, 1, 1), (-4.5, 2, -1, 1), (1.5, -6, -1, -1), (4.5, -6, 1, -1),
                         (4.5, 6, 1, 1), (-4.5, 6, -1, 1), (-4.5, 3, -1, -1), (1.5, 3, -1, -1)):
        corner_fill(m, x, y, sx, sy)
    pave(m, -4.5, .5, -6, 2, size=1.05)
    pave(m, 1.5, 4.5, -6, 3, "timber")
    pave(m, -4.5, 4.5, 3, 6, "timber")
    # A stone basin tucked into the courtyard corner, all that is left of the drawing's pool.
    p = P.Part("han_basin")
    for x, y in (((-.72, .5), (.78, 1.0)), ((-.72, -.5), (1.0, 2.0))):
        p.box(x, y, (0, .52), "stone", .04)
    p.box((-.5, .5), (1.0, 2.0), (0, .4), "water", 0, 0)
    p.snow(P.flat(.52), (-.72, -.5), (1.0, 1.98), .1, drip=.12, step=.2)
    p.snow(P.flat(.52), (-.3, .46), (.8, .98), .1, drip=.12, step=.2)
    absorb(m, p)
    for s, a in ((north, -3.35), (east, .28), (sides["W"], -3.35)):
        B.lantern(m if s in (north, east) else roof, s.p(a, 1.75 if s in (north, east) else 2.42, -.03), s.n, .8)

    # Two equal gables meet over the north-east corner.
    S, tan = 2.88, .56
    zr = H + .4 + tan * 2.5
    # Cuts drop the eaves that would hang inside the other wing.
    for T, t0, t1, ends, cuts in (
            (lambda s, t, z: V(3 + s, t, z), -7.38, 7.38, (True, True), {-1: [(2.6, 6.4, S - .05)]}),
            (lambda s, t, z: V(t, 4.5 + s, z), -5.88, 3.0, (True, False), {-1: [(.6, 2.9, 2.42)], 1: [(.2, 2.9, 2.42)]})):
        B.gable(roof, T, S, t0, t1, zr, tan, .34, ends=ends, cuts=cuts, cell=1.6, icicles=.3, zmin=2.32)
        for t, edge in ((t0 + .42, t0), (t1 - .42, t1)):
            if edge != 3.0:
                pediment(roof, T, 2.5, S, t, edge, H, zr, tan, struts=1.25)
        for x in (-1, 1):
            end = t1 - .4 if ends[1] else t1 - 2.5
            beam(roof, T(x * 2.4, t0 + .4, H + .1), T(x * 2.4, end, H + .1), .22, .24, bev=0)
    # Plain walls: a board roof on beam ends with a fat broken snow roll, as on the drawing's front.
    for s, a, b in ((sides["S"], -5.5, .1), (sides["W"], -7, 1.6)):
        k = 3 if s.ns else 4
        for i in range(k):
            x0, x1 = a + (b - a) * i / k, a + (b - a) * (i + 1) / k
            lift = .1 if i % 2 else 0
            if not s.ns and i == 0:
                x0 += 1.16                       # the south wall owns the corner
            s.box(roof, (x0 - (.16 if s.ns and not i else 0), x1 - .02), (H, H + .2 + lift), (.16, -1.12), "timber", .04)
            q = s.p(x0 + (0 if s.ns and not i else .03), 0, .12), s.p(x1 - .05, 0, -1.08)
            B.snow_cap(roof, *sorted((q[0].x, q[1].x)), *sorted((q[0].y, q[1].y)), H + .2 + lift, .3, .22, .3, .8, .3, .45)
            for x in (x0 + .25, x1 - .25):
                beam(roof, s.p(x, H + .02, .27), s.p(x, H + .02, -1.25), .2, .18, "timber_dark", 0)
    doors = [(s, g) for s in sides.values() for g in s.gaps]
    return dict(doors=[*doors, (north, -3.0), (east, -2.0)], sides=sides,
                clear=[(-4.5, .2, -6, .7), (-4.5, -.8, -6, 1.7), (1.5, 4.5, -6, 6), (-4.5, 4.5, 3, 6)])


# ---------------------------------------------------------------- 18 soyunma_evi

def leaf(m, s, a, w):
    """Door leaf folded back flat against the wall."""
    B.planks(m, rect(a, a + w, .34, 2.2), s.on(-.15), s.n, .24, .05)
    for z in (.6, 1.8):
        s.box(m, (a + .04, a + w - .04), (z, z + .14), (-.02, -.1), "timber_dark", .02)
    s.box(m, (a + w * .8, a + w * .8 + .06), (1.1, 1.3), (0, -.09), "metal", 0)


def soyunma_evi(m, roof):
    W, D = 5, 9
    sides = ring(m, W, D, {"W": [1, 6], "E": [3], "S": [2]}, skin="boards", inside="planks", brace=False, foot=.34,
                 windows={"W": [-.68, .68], "E": [-3.45, 3.72], "N": [0], "S": [-1.3]}, w=.95)
    corner_posts(m, W, D)
    pave(m, -1.5, 1.5, -3.5, 3.5, "timber")
    s = sides["E"]
    g = s.gaps[0]
    leaf(m, s, g - .3 - .9, .9)
    leaf(m, s, g + 2.3, .9)
    # Peg rails with bath towels, sunk into the inner wall panels.
    for q, spots in ((back(sides["N"]), (-.75, -.1, .6)), (back(sides["E"]), (-2.6, -1.9, -1.2)), (back(sides["W"]), (-.7, 0, .7))):
        q.box(m, (spots[0] - .35, spots[-1] + .35), (1.72, 1.84), (-.06, -.17), "timber_dark", .02)
        for i, a in enumerate(spots):
            q.box(m, (a - .2, a + .2), (.85 + r(0, .25), 1.8), (-.01, -.15), "towel" if i % 2 else "cloth", .035, .02)

    def T(a, t, z):
        return V(a, t, z)

    S, tan = 2.88, .66
    zr = H + .4 + tan * 2.5
    B.gable(roof, T, S, -4.95, 4.95, zr, tan, .42, cell=1.0, icicles=.15, zmin=2.32)
    for sg in (-1, 1):
        pediment(roof, T, 2.5, S, sg * 4.46, sg * 4.95, H, zr, tan, tie=.24, king=False)
        beam(roof, V(sg * 2.36, -4.5, H + .15), V(sg * 2.36, 4.5, H + .15), .26, .34)
        for x in (-2.3, 2.3):
            beam(roof, V(x, sg * 4.3, H + .12), V(x, sg * 5.0, H + .12), .24, .24, "timber_dark")
        f = B.Side("S" if sg < 0 else "N", W, D)
        z = 2.92
        f.box(roof, (-.36, .36), (z, z + .66), (.03, -.1), "stone_dark", 0)
        for x in (-.38, 0, .38):
            f.box(roof, (x - .05, x + .05), (z - .02, z + .68), (.1, -.05), "timber", .015)
        for h in (z - .1, z + .3, z + .66):
            f.box(roof, (-.48, .48), (h, h + (.05 if h == z + .3 else .11)), (.13, -.05), "timber", .02)
        frost(roof, [(-.46, -.0), (.46, -.0), (.46, .13), (-.46, .13)], lambda a, d, f=f: f.p(a, z, d), Z, .07, .3, .03, .02)
    # Little snowed-in canopy over the gable door.
    s, c = sides["S"], sides["S"].gaps[0] + 1
    s.box(roof, (c - 1.35, c + 1.35), (H + .0, H + .15), (.42, -.1), "timber", .035)
    for x in (c - 1.15, c + 1.15):
        beam(roof, s.p(x, 2.24, .02), s.p(x, H + .02, .34), .13, .13, "timber_dark")
    q = s.p(c - 1.32, 0, .4), s.p(c + 1.32, 0, .02)
    B.snow_cap(roof, q[0].x, q[1].x, q[0].y, q[1].y, H + .14, .16, .1, .12, .45, .3)
    return dict(sides=sides, doors=[(s, g) for s in sides.values() for g in s.gaps], clear=[(-1.5, 1.5, -3.5, 3.5)])


# ---------------------------------------------------------------- 19 kazan_dairesi

def pipe(m, path, rad=.09, mat="metal", sides=7):
    """Round pipe along a polyline with a collar at every joint."""
    path = [Vector(p) for p in path]
    for a, b in zip(path, path[1:]):
        q = (b - a).to_track_quat("Z", "Y")
        ends = [c + q @ V(rad * math.cos(math.tau * i / sides), rad * math.sin(math.tau * i / sides), 0)
                for c in (a, b) for i in range(sides)]
        m.add(ends, [tuple(range(sides)), tuple(range(sides, 2 * sides))]
              + [(i, (i + 1) % sides, sides + (i + 1) % sides, sides + i) for i in range(sides)], mat)
    for p in path[1:-1]:
        k = rad * 1.35
        box(m, p - V(k, k, k), p + V(k, k, k), mat, k * .55)


def boiler(m, x, y, rad):
    """Riveted boiler on a brick firebox; front looks south."""
    box(m, (x - rad, y - rad, 0), (x + rad, y + rad + .2, .62), "stone_dark", .05)
    for i in (-1, 1):
        box(m, (x + i * rad, y - rad - .06, 0), (x + i * .34, y - rad + .3, .7), "stone", .05, .02)
    box(m, (x - rad, y - rad - .06, .52), (x + rad, y - rad + .3, .74), "stone", .05, .02)
    box(m, (x - .33, y - rad - .02, .1), (x + .33, y - rad + .1, .5), "glow", 0)
    for i in (-.2, 0, .2):
        box(m, (x + i - .025, y - rad - .05, .08), (x + i + .025, y - rad, .52), "metal", 0)
    k = rad * .97
    B.lathe(m, V(x, y, 0), [(k, .7), (k, 1.75), (k * .8, 1.98), (k * .35, 2.1), (.12, 2.12)], "metal", 14)
    for z in (.76, 1.22, 1.68):
        B.lathe(m, V(x, y, z), [(k + .035, 0), (k + .035, .09)], "stone_dark", 14)
    c = V(x, y - k, 1.47)
    for rad2, d, mat in ((.15, .06, "stone_dark"), (.115, .085, "towel")):       # pressure gauge
        pts = [c + V(rad2 * math.cos(math.tau * i / 8), e, rad2 * math.sin(math.tau * i / 8)) for e in (.05, -d) for i in range(8)]
        m.add(pts, [tuple(range(8)), tuple(range(8, 16))] + [(i, (i + 1) % 8, 8 + (i + 1) % 8, 8 + i) for i in range(8)], mat)


def bent_roof(roof, sides, X, Y, top, th=.36, n=8):
    """Shallow four-gabled roof (low corners, high middles) with one lumpy snow blanket."""
    grid = [[V(x, y, top(x, y)) for y in (-Y, 0, Y)] for x in (-X, 0, X)]
    B.sheet(roof, grid, [[p - Z * .14 for p in row] for row in grid], "roof")
    snow, low = [], []
    for i in range(n + 1):
        row, base = [], []
        for j in range(n + 1):
            x, y = -X + 2 * X * i / n, -Y + 2 * Y * j / n
            rim = i in (0, n) or j in (0, n)
            base.append(V(x, y, top(x, y) - .05))
            if not rim:
                x, y = x + r(-.3, .3), y + r(-.3, .3)
            row.append(V(x, y, top(x, y) + th * (.7 if rim else r(.6, 1.6))))
        snow.append(row)
        low.append(base)
    B.sheet(roof, snow, low, "snow")
    loop = ([(i, 0) for i in range(n)] + [(n, j) for j in range(n)]
            + [(i, n) for i in range(n, 0, -1)] + [(0, j) for j in range(n, 0, -1)])
    B.lip(roof, [snow[i][j] for i, j in loop],
          [V((i == n) - (i == 0), (j == n) - (j == 0), 0).normalized() for i, j in loop],
          th * .7, True, drop=.17, drip=.24, icicles=.25)
    for s in sides.values():
        L, edge, full = s.half, (Y if s.ns else X), (X if s.ns else Y)

        def under(a, d=0.0, s=s):
            p = s.p(a, 0, d)
            return top(p.x, p.y) - .15

        k = 5
        poly = [(.1 - L, H), (L - .1, H), (L - .1, under(L - .1)), (0, under(0)), (.1 - L, under(L - .1))]
        roof.add([s.p(a, z, d) for d in (-B.CORE, -.6) for a, z in poly],
                 [tuple(range(k)), tuple(reversed(range(k, 2 * k)))]
                 + [((i + 1) % k, i, k + i, k + (i + 1) % k) for i in range(k)], "stone_dark")
        stones(roof, poly, s.on(-B.CORE), s.n, .7)
        d = edge - s.o.length - .1
        for sg in (-1, 1):
            beam(roof, s.p(-sg * .04, under(0, d) - .1, d), s.p(sg * (full + .02), under(full, d) - .1, d), .2, .34, bev=.04)
            for a in (.32, .78):
                a *= sg * L
                beam(roof, s.p(a, under(a) - .2, -.3), s.p(a, under(a) - .2, d + .16), .28, .26, "timber_dark")


def kazan_dairesi(m, roof):
    W, D = 7, 7
    sides = B.stone_walls(m, W, D, {"S": [3], "W": [3]}, cell=.86, jamb=.44)
    B.floor(m, W, D, sides, "stone", 1.2)
    for s in sides.values():
        for g in s.gaps:           # cut stone portal instead of timber
            for x0, x1 in ((g - .44, g), (g + 2, g + 2.44)):
                s.box(m, (x0, x1), (0, 1.3), (0, -1), "stone", .05)
                s.box(m, (x0, x1), (1.315, 2.3), (0, -1), "stone", .05)
            s.box(roof, (g - .56, g + 2.56), (2.302, 2.78), (.08, -.98), "stone", .07)
            frost(roof, rect(g - .5, g + 2.5, -.1, .06), lambda a, d, s=s: s.p(a, 2.77, d), Z, .1, .3, .06, .03)
    for x in (-1.32, 1.32):
        boiler(m, x, 1.62, .82)
    # Header pipe across both boilers and into the wall, coal heap between them.
    pipe(m, [(-1.32, 1.62, 2.05), (-1.32, 1.62, 2.34), (1.32, 1.62, 2.34), (1.32, 1.62, 2.05)], .11)
    pipe(m, [(0, 1.62, 2.34), (0, 2.6, 2.34)], .11)
    pipe(m, [(0, 2.35, 0), (0, 2.35, 2.3)], .1)
    p = P.Part("coal")
    for x, y, a, h in ((0, 1.9, .46, .55), (.12, 1.35, .36, .3), (-.2, 1.5, .34, .36)):
        p.rock((x, y, 0), a, a, h, "stone_dark", 7)
    absorb(m, p)

    X, Y, c0, rise = W / 2 + .42, D / 2 + .42, 2.72, .58

    def top(x, y):
        return c0 + rise * (2 - min(1, abs(x) / X) - min(1, abs(y) / Y))

    bent_roof(roof, sides, X, Y, top, .34)
    # Big tapered stack over the boilers, second flue stub and a dead branch bundle.
    c = V(-1.32, 1.5, 0)
    z = top(c.x, c.y)
    B.lathe(roof, c, [(.72, z - .3), (.7, z + .45), (.62, z + .5), (.44, z + 2.7), (.6, z + 2.72), (.62, z + 3.12), (.46, z + 3.12), (.44, z + 2.9)],
            "metal", 10)
    B.lathe(roof, c, [(.45, z + 2.9), (.45, z + 2.93)], "stone_dark", 10)
    for h, k in ((.45, .74), (2.68, .6)):
        B.lathe(roof, c, [(k, z + h), (k, z + h + .08)], "stone_dark", 10)
    B.lathe(roof, c, [(1.05, z + .1), (.95, z + .42), (.72, z + .56)], "snow", 9)
    for a in range(4, 9):
        t = math.tau * a / 10
        roof.add([c + V(math.cos(t + e) * k, math.sin(t + e) * k, z + 3.12 + h) for e in (0, .63) for k, h in ((.62, -.06), (.64, .05), (.54, .15), (.45, .02))],
                 [(0, 1, 2, 3), (7, 6, 5, 4)] + [(i, (i + 1) % 4, 4 + (i + 1) % 4, 4 + i) for i in range(4)], "snow")
    z = top(1.3, -.6)
    box(roof, (.95, -.95, z - .1), (1.65, -.25, z + .78), "stone", .06, .02)
    B.snow_cap(roof, .98, 1.62, -.92, -.28, z + .76, .16, .1, .1, .35)
    p = P.Part('twigs')
    p.mound(P.flat(top(2.1, 1.75) + .22), 2.1, 1.75, .75, .7, .28)
    absorb(roof, p)
    for a, b in ((-.1, .45), (.35, -.35), (.5, .3)):
        q = V(1.9 + a, 1.6 + b, top(1.9, 1.6) + .42)
        beam(roof, q - V(.36, .3 * (1 if a > 0 else -1), .02), q + V(.36, .3 * (1 if a > 0 else -1), .12), .09, .09, "timber_dark", .02)
    # Downpipes, hugging the walls inside the footprint.
    for s, a in ((sides["S"], 2.52), (sides["W"], -2.3)):
        pipe(roof, [s.p(a, 2.75, .28), s.p(a, 2.6, .28), s.p(a, 2.38, -.15), s.p(a, 2.21, -.15)], .1)
        pipe(m, [s.p(a, 2.215, -.15), s.p(a, .3, -.15), s.p(a - .28, .16, -.15)], .1)
        for z in (.8, 1.7):
            s.box(m, (a - .15, a + .15), (z, z + .08), (-.004, -.2), "stone_dark", 0)
    return dict(sides=sides, doors=[(s, g) for s in sides.values() for g in s.gaps], clear=[(-2.5, 2.5, -2.5, .7)])


# ---------------------------------------------------------------- 20 degirmen

def wheel(m, s, c, zc, R, w, d0):
    """Undershot wheel in the plane of side s; d0 is its outer face, w its width."""
    N = 14

    def at(t, rad, d):
        return s.p(c + rad * math.cos(t), zc + rad * math.sin(t), d)

    def wedge(t0, t1, r0, r1, d1, d2, mat):
        pts = [at(t, k, d) for d in (d1, d2) for t, k in ((t0, r0), (t1, r0), (t1, r1), (t0, r1))]
        m.add(pts, [(0, 1, 2, 3), (7, 6, 5, 4)] + [(i, i + 4, (i + 1) % 4 + 4, (i + 1) % 4) for i in range(4)], mat)

    step = math.tau / N
    for i in range(N):
        t = i * step
        for k in (0, 1):
            a = d0 - k * (w - .09)
            lift = .012 * (i % 2)
            wedge(t + .012, t + step - .012, R - .34, R - lift * 2, a - lift, a - .09, "timber")
        wedge(t, t + step, R - .36, R - .31, d0 - .06, d0 - w + .04, "timber_dark")      # drum behind the paddles
        wedge(t + step * .4, t + step * .6, R - .32, R + (.0 if i % 2 else -.02), d0 - .07, d0 - w + .05, "timber")
    for i in range(8):
        t = math.tau * i / 8 + .2
        beam(m, at(t, .1, d0 - .1), at(t, R - .3, d0 - .1), .13, .1, "timber", .02, up=s.n)
        if i % 2:
            beam(m, at(t, .1, d0 - w + .1), at(t, R - .3, d0 - w + .1), .12, .09, "timber_dark", 0, up=s.n)
    for rad, a, b, mat in ((.24, d0 - .02, d0 - w, "timber"), (.13, d0, d0 - w - .3, "metal")):
        pts = [at(math.tau * i / 10, rad, d) for d in (a, b) for i in range(10)]
        m.add(pts, [tuple(range(10)), tuple(range(10, 20))] + [(i, (i + 1) % 10, 10 + (i + 1) % 10, 10 + i) for i in range(10)], mat)
    for i in range(N):             # snow on the upper rim and paddles
        t = (i + .5) * step
        if math.sin(t) > .72:
            pts = [at(t + q * step * .46, R + h, d) for d in (d0 + .005, d0 - w) for q, h in
                   ((-1, -.03), (1, -.03), (.85, r(.05, .09)), (-.85, r(.05, .09)))]
            m.add(pts, [(0, 1, 2, 3), (7, 6, 5, 4)] + [(k, k + 4, (k + 1) % 4 + 4, (k + 1) % 4) for k in range(4)], "snow")


def degirmen(m, roof):
    W, D, foot, pit = 6, 7, 1.42, .52
    sides = {}
    wheels = {"S": (0, 1.56), "W": (-.35, 1.34)}    # centre along the wall, radius
    doors = {"N": [2], "E": [2]}
    for name in "NESW":
        s = sides[name] = B.Side(name, W, D)
        s.gaps = [s.door(o) for o in doors.get(name, ())]
        lim = s.half - (.2 if s.ns else .8)
        look = dict(foot=foot, brace=True, w=.9)
        if name in wheels:
            c, R = wheels[name]
            a, b = c - R - .3, c + R + .3
            core(m, s, -lim, lim, [], (-.2 - pit, -.8))
            for x0, x1 in ((-lim, a), (b, lim)):
                s.box(m, (x0, x1), (0, H - .03), (-.2, -.25 - pit), "stone_dark", 0)
                edge = x1 if x1 == a else x0
                z = 0
                for i, h in enumerate((.5, .46, .5)):         # dressed stones at the pit's mouth
                    k = .5 if i % 2 else .38
                    s.box(m, (edge, edge + (k if edge == b else -k)), (z, z + h - .015), (-.005, -.3 - pit), "stone" if i != 1 else "stone_dark", .05, .015)
                    z += h
            face(m, s, .45 - s.half, a, foot=foot, brace=False)
            face(m, s, b, s.half - .45, foot=foot, brace=False)
            face(m, shifted(s, -pit), a, b, foot=foot, snow=False, brace=False, bay=1.2)
            s.box(m, (a, b), (0, .05), (-.04, -pit - .1), "ice", 0)
            wheel(m, s, c, R + .06, R, pit - .04, -.01)
            B.drift(m, shifted(s, -pit + .1), a + .1, b - .1, .03, .3, .2)
            x = c + .1
            beam(m, s.p(x, .06, -.045), s.p(c, R + .1, -.045), .08, .2, "timber", .02, up=s.n.cross(Z) + Z * .01)
        else:
            core(m, s, -lim, lim, s.gaps)
            face(m, s, .45 - s.half, s.half - .45, s.gaps, **look)
        face(m, back(s), 1 - s.half, s.half - 1, s.gaps, "planks", .12, snow=False, brace=False)
    B.quoins(m, W, D, (.5, .46, foot - .96), long=.8, short=.5)
    for sx in (-1, 1):
        for sy in (-1, 1):
            x, y = sx * (W / 2 - .02), sy * (D / 2 - .02)
            box(m, (x, y, foot - .02), (x - sx * .46, y - sy * .46, H), "timber", .045)
            corner_fill(m, sx * 2, sy * 2.5, sx, sy)
    pave(m, -2, 2, -2.5, 2.5, "timber")

    def T(a, t, z):
        return V(a, t, z)

    S, tan = 3.36, .84
    zr = H + .46 + tan * 3
    c = wheels["W"][0]
    half = 2.0
    B.gable(roof, T, S, -3.95, 3.95, zr, tan, .36, cuts={-1: [(c - half, c + half, 2.95)]}, cell=1.0, icicles=.5, zmin=2.32)
    for sg in (-1, 1):
        inset_ = pit if sg < 0 else 0
        f = B.Side("S" if sg < 0 else "N", W, D)
        pediment(roof, T, 3, S, sg * (3.46 - inset_), sg * 3.95, H, zr, tan, "plaster", king=False, struts=0)
        f = shifted(f, -inset_)
        for x in (-1, 1):          # posts and slanted studs of the half-timbered gable
            beam(roof, f.p(x * .62, H + .1, .0), f.p(x * .62, zr - .3 - tan * .62, .0), .17, .18, up=f.n)
            beam(roof, f.p(x * 2.5, H + .2, .0), f.p(x * 1.3, zr - .3 - tan * 1.3, .0), .17, .16, up=f.n)
        z = 3.52
        f.box(roof, (-.34, .34), (z, z + .72), (.04, -.1), "stone_dark", 0)
        for x in (-.37, 0, .37):
            f.box(roof, (x - .05, x + .05), (z, z + .72), (.12, -.05), "timber", .015)
        for h, k in ((z - .1, .12), (z + .34, .05), (z + .7, .12)):
            f.box(roof, (-.5, .5), (h, h + k), (.15, -.05), "timber", .02)
        for x in (-2.8, 2.8):
            beam(roof, V(x, sg * 3.2, H + .12), V(x, sg * 4.0, H + .12), .26, .26, "timber_dark")
        beam(roof, V(sg * 2.86, -3.4, H + .15), V(sg * 2.86, 3.4, H + .15), .26, .34)
    # Ledges of the wheel pits carry snow under the eaves.
    s = sides["S"]
    for a, b in ((-2.95, -1.92), (1.92, 2.95)):
        frost(roof, rect(a, b, -.5, -.02), lambda x, d: s.p(x, H, d), Z, .16, .3, .06)

    def C(a, t, z):
        return V(-t, c + a, z)

    slope, top = 1.0, zr - tan * S + half * 1.0 + .12
    B.gable(roof, C, half, 1.0, 3.45, top, slope, .28, ends=(False, True), cell=.8, icicles=.5, zmin=2.5)
    pediment(roof, C, half - .16, half, 2.98, 3.45, H, top, slope, "plaster", tie=.24, struts=.7, fascia=.26)
    # The bare ridge beam of the drawing, resting on the snow.
    beam(roof, V(0, -2.4, zr + .36), V(.03, 2.2, zr + .42), .26, .24, "timber", .04)
    for y in (-1.7, 1.2):
        beam(roof, V(-.42, y, zr + .16), V(.42, y, zr + .16), .16, .16, "timber_dark")
    frost(roof, rect(-.13, .13, -1.4, .6), level(zr + .5), Z, .09, .3, .06, .03)
    return dict(sides=sides, doors=[(s, g) for s in sides.values() for g in s.gaps], clear=[(-2, 2, -2.5, 2.5)],
                depth={"S": .95, "W": .95})


# ---------------------------------------------------------------- 21 kizak_ahiri

def sled(m, at, L=1.75, w=.52):
    """Wooden sled; at(along, across, up) places it. Runners curl up at the front."""
    up = (at(0, 0, 1) - at(0, 0, 0)).normalized()
    path = [(-L / 2, .06), (L * .3, .05), (L * .43, .12), (L * .5, .3), (L * .47, .44)]
    for k in (-1, 1):
        y = k * (w / 2 - .05)
        for (a, z), (b, q) in zip(path, path[1:]):
            beam(m, at(a, y, z), at(b, y, q), .07, .08, "timber_dark", 0, up)
        for a in (-L * .36, 0, L * .3):
            beam(m, at(a, y, .06), at(a, y, .26), .06, .06, "timber_dark", 0, up)
        beam(m, at(-L * .46, y, .27), at(L * .4, y, .27), .07, .06, "timber_dark", 0, up)
    beam(m, at(L * .47, -w / 2 + .02, .44), at(L * .47, w / 2 - .02, .44), .07, .07, "timber", .015, up)
    n = 6
    for i in range(n):
        a = -L * .47 + L * .86 * (i + .5) / n
        beam(m, at(a, -w / 2, .325), at(a, w / 2, .325), L * .86 / n - .03, .05, "timber", .012, up)


def kizak_ahiri(m, roof):
    W, D = 5, 9
    sides = {name: B.Side(name, W, D) for name in "EW"}
    slabs(m, -W / 2 + .03, W / 2 - .03, -D / 2 + .03, D / 2 - .03)
    for name, s in sides.items():
        s.box(m, (-4.2, 4.2), (0, H - .03), (-.2, -.36), "timber_dark", 0)
        face(m, s, -4.05, 4.05, skin="planks", foot=.3, windows=[-1.35, 1.35], bay=2.7, brace=False)
        q = shifted(back(s), -.0)
        q.o = s.p(0, 0, -.52)      # inner face of the thin wall; the 1 m band inside it stores the sleds
        for i in range(3):
            a, b = -4.05 + 2.7 * i, -1.35 + 2.7 * i
            B.planks(m, rect(a, b, 0, 2.28), q.on(-.18), q.n, .45, .04)
            for x, y in (((a + .15, .3), (b - .15, 2.15)), ((b - .15, .3), (a + .15, 2.15))):
                if i != 1:
                    beam(m, q.p(*x, -.09), q.p(*y, -.09), .08, .16, "timber", .015, up=q.n.cross(Z) + Z * .01)
        q.box(m, (-4.2, 4.2), (2.24, H), (0, -.2), "timber", .035)
        for a in (-1.35, 1.35):
            q.box(m, (a - .13, a + .13), (0, 2.3), (.02, -.2), "timber", .03)
        for k in (-1, 1):          # corner posts with stone shoes, one metre deep like the wall band
            for d0, d1 in ((-.02, -.47), (-.6, -.98)):
                s.box(m, (k * 4.48, k * 4.04), (.26, H), (d0, d1), "timber", .05)
                s.box(m, (k * 4.5, k * 4.0), (0, .3), (d0 + .02, d1 - .02), "stone", .045, .015)
            s.box(m, (k * 4.3, k * 4.14), (.2, H - .04), (-.4, -.7), "timber_dark", 0)
            s.box(m, (k * 4.49, k * 4.02), (H - .26, H + .01), (.02, -1), "timber", .04)

        def flat(a0, d0, turn=1, s=s):
            return lambda a, y, z: s.p(a0 + a * turn, z + .02, d0 + y)

        def lean(a0, tilt=.2, s=s):
            """Standing on its tail with the slats facing the aisle."""
            ca, sa = math.cos(tilt), math.sin(tilt)
            return lambda a, y, z: s.p(a0 + y, .03 + (a + .875) * ca + (z - .03) * sa * .6,
                                       -.99 + (a + .875) * sa * .95 + (.44 - z) * ca * .5)

        flip = 1 if name == "W" else -1
        sled(m, flat(-2.75 * flip, -.71, flip))
        sled(m, lean(-.72 * flip, .14))
        sled(m, lean(.1 * flip, .12))
        sled(m, flat(2.95 * flip, -.71, -flip))
        for d, z in ((-.62, .1), (-.86, .1), (-.74, .29)):      # spare beams
            x = 1.35 * flip
            beam(m, s.p(x - .75 + r(-.08, .08), z, d), s.p(x + .75 + r(-.08, .08), z, d), .2, .18, "timber" if z < .2 else "timber_dark", .03)
        for z, d in ((1.9, -.62),):                               # harness on a peg
            s.box(m, (.75 * flip - .1, .75 * flip + .1), (1.2, z), (d, d - .06), "cloth", .02)

    def T(a, t, z):
        return V(a, t, z)

    S, tan = 2.84, .8
    zr = H + .4 + tan * 2.5
    B.gable(roof, T, S, -4.95, 4.95, zr, tan, .42, cell=1.05, icicles=.25, zmin=2.32)
    for sg in (-1, 1):             # open trusses, daylight under the ridge
        pediment(roof, T, 2.5, S, sg * 4.24, sg * 4.95, H, zr, tan, None, tie=0, king=False, fascia=.36)
        beam(roof, V(sg * 2.3, -4.5, H + .12), V(sg * 2.3, 4.5, H + .12), .34, .28)
    for t in (-4.24, -1.35, 1.35, 4.24):
        if abs(t) < 2:
            beam(roof, V(-2.4, t, H + .13), V(2.4, t, H + .13), .2, .22)
        beam(roof, V(-1.1, t, zr - .3 - tan * 1.0), V(1.1, t, zr - .3 - tan * 1.0), .18, .22)
        beam(roof, V(0, t, zr - .3 - tan * 1.0), V(0, t, zr - .2), .18, .18)
        for x in (-1, 1):
            beam(roof, V(x * 2.4, t, zr - .26 - tan * 2.4), V(0, t, zr - .26), .16, .18, "timber_dark")
    p = P.Part("ahir")             # hay hatch half buried on the west slope, as in the drawing
    z = zr - tan * 1.5
    p.box((-1.95, -1.15), (1.5, 2.4), (z - .3, z + .72), "timber_dark", .03)
    p.box((-2.03, -1.1), (1.42, 2.48), (z + .7, z + .8), "timber", .03)
    p.snow(P.flat(z + .8), (-2.02, -1.12), (1.44, 2.46), .2, step=.28, drip=.14)
    absorb(roof, p)
    for a, b, c, d in ((-1.35, -1.9, -2.0, -1.3), (-1.75, -1.75, -1.25, -1.4), (-1.6, -1.2, -2.1, -.9)):
        beam(roof, V(a, b, zr - tan * abs(a) + .5), V(c, d, zr - tan * abs(c) + .56), .09, .09, "timber_dark", .02)
    return dict(sides=sides, doors=[], clear=[(-1.5, 1.5, -4.5, 4.5)], depth={"E": .4, "W": .4})


# ---------------------------------------------------------------- 22 buhar_avlusu

def pillar(m, cx, cy, half=.5, top=2.12, base=.32, taper=.1):
    """Faceted square pillar on a plinth, 1 x 1 m at the foot."""
    box(m, (cx - half, cy - half, 0), (cx + half, cy + half, base), "stone", .05, .015)
    a, b = half - .09, half - .09 - taper * .5
    pts = [V(cx + x * k, cy + y * k, z) for k, z in ((a, base - .02), (b, top)) for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    m.add(pts, [(3, 2, 1, 0), (4, 5, 6, 7)] + [(i, (i + 1) % 4, 4 + (i + 1) % 4, 4 + i) for i in range(4)], "stone_dark")
    for i in range(4):
        p0, p1, q1, q0 = pts[i], pts[(i + 1) % 4], pts[4 + (i + 1) % 4], pts[4 + i]
        n = (p1 - p0).cross(q0 - p0).normalized()
        w, h = (p1 - p0).length, top - base
        at = lambda u, v: p0.lerp(p1, u / w).lerp(q0.lerp(q1, u / w), v / h)  # noqa: E731
        cut = r(.35, .6) * h
        slant = r(-.18, .18)
        for poly in ([(0, 0), (w, 0), (w, cut + slant), (0, cut - slant)], [(0, cut - slant), (w, cut + slant), (w, h), (0, h)]):
            tile(m, [at(*c) for c in poly], n, .05, "stone" if rnd.random() < .85 else "stone_dark", .008, .04, .016)


def basin(p, x0, x1, y0, y1, cut, rim=.34, h=.46, water=.34):
    """Raised pool with two cut corners. cut: which corners, as (sx, sy)."""
    def outline(k):
        out = []
        for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            x, y = (x0 + k if sx < 0 else x1 - k), (y0 + k if sy < 0 else y1 - k)
            c = .62 - k * .55
            if (sx, sy) in cut:
                a, b = (x - sx * c, y), (x, y - sy * c)
                out += [a, b]
            else:
                out.append((x, y))
        # counter-clockwise whatever the order of the cut points
        mid = (x0 + x1) / 2, (y0 + y1) / 2
        return sorted(out, key=lambda q: math.atan2(q[1] - mid[1], q[0] - mid[0]))

    outer, inner = outline(0), outline(rim)
    n = len(outer)
    for i in range(n):
        a, b, c, d = outer[i], outer[(i + 1) % n], inner[(i + 1) % n], inner[i]
        k = max(1, round(math.dist(a, b) / 1.1))
        for j in range(k):
            f0, f1 = j / k + .006, (j + 1) / k - .006
            quad = [(q[0] + (w[0] - q[0]) * f, q[1] + (w[1] - q[1]) * f) for q, w, f in ((a, b, f0), (a, b, f1), (d, c, f1), (d, c, f0))]
            p.hexa([Vector((*q, 0)) for q in quad] + [Vector((*q, h + p.j(.012))) for q in quad],
                   "stone" if p.r.random() < .8 else "stone_dark", .035)
    pool(p, [Vector((*q, 0)) for q in outline(rim - .03)], water)


def pool(p, outline, z, depth=.2):
    """Water with a few ripples facets, closed underneath."""
    c = sum(outline, Vector()) / len(outline)
    n = len(outline)
    rim = [Vector((q.x, q.y, z)) for q in outline]
    mid = [c.lerp(q.lerp(outline[(i + 1) % n], .5 + p.j(.2)), .55 + p.j(.1)) for i, q in enumerate(outline)]
    mid = [Vector((q.x, q.y, z + p.j(.03))) for q in mid]
    low = [Vector((q.x, q.y, z - depth)) for q in outline]
    faces = [tuple(range(2 * n + 1, 3 * n + 1))]
    for i in range(n):
        b = (i + 1) % n
        faces += [(i, b, n + i), (n + i, b, n + b), (n + i, n + b, 2 * n), (i, 2 * n + 1 + i, 2 * n + 1 + b, b)]
    p.add([*rim, *mid, Vector((c.x, c.y, z + .02)), *low], faces, "water")


def buhar_avlusu(m, _):
    W, D = 11, 11
    sides = {name: B.Side(name, W, D) for name in "NE"}
    e = W / 2
    slabs(m, -e + .55, e - .9, -e + .55, e - .9)
    for name in "SW":              # kerb of long slabs flush with the paving
        s = B.Side(name, W, D)
        for i in range(8):
            a, b = -e + W * i / 8, -e + W * (i + 1) / 8
            if name == "W" and i == 0:
                a += .57
            tile(m, [s.p(x, 0, d) for x, d in rect(a, b, -.56, 0)], Z, .02, "stone" if i % 3 else "stone_dark", .012, .02)
    for name, s in sides.items():
        end = e - (.18 if s.ns else .3)
        s.box(m, (-e + .18, end), (0, 2.5), (-.18, -.42), "stone_dark", 0)
        stones(m, rect(-e + .3, e - .5, 0, 2.1), s.on(-.18), s.n, .92)
        stones(m, rect(-e + .5, e - 1, 0, 2.1), s.on(-.42), -s.n, 1.0, .06)
        B.drift(m, s, -e + .6, -e + 4.4)
        B.drift(m, s, .8, e - 1.0)
        spots = (-5, -1.7, 1.7) if s.ns else (-5, -1.7, 1.7)
        for a in spots:
            q = s.p(a, 0, -.5)
            pillar(m, q.x, q.y)
        # Stone bench of rough blocks between the pillars, only 1 m band deep.
        for a, b in ((-4.45, -2.25), (-1.15, 1.15), (2.25, 4.4)):
            s.box(m, (a, b), (0, .44), (-.45, -.86), "stone_dark", .05, .03)
            frost(m, rect(a + .08, b - .08, -.84, -.48), lambda x, d, s=s: s.p(x, .43, d), Z, .11, .35, .1)
        # Heavy lintel in uneven lengths with broken snow rolls.
        cuts = [-e, -2.9, -.4, 2.3, e] if s.ns else [-e, -3.1, .3, 2.6, e - 1.0]
        for i, (a, b) in enumerate(zip(cuts, cuts[1:])):
            h = 2.62 + (.0, .05, -.03, .03)[i]
            s.box(m, (a, b - .02), (2.1, h), (0, -1), "stone", .06, .02)
            lo, hi = a + (.08 if i else .1), b - (.35 if i % 2 else .12)
            q = s.p(lo, 0, -.06), s.p(hi, 0, -.92)
            B.snow_cap(m, *sorted((q[0].x, q[1].x)), *sorted((q[0].y, q[1].y)), h - .01, .24, .2, .3, .5, .5, .3)
            c = r(lo + .5, hi - .5)
            frost(m, rect(c - .42, c + .42, -.85, -.1), lambda x, d, s=s, h=h: s.p(x, h + .2, d), Z, .2, .3, .1, .16)
    corner = e - .5
    pillar(m, corner, corner)
    for x, y, t in ((-corner, -corner, 2.5), (0, -corner, 2.35), (-corner, 0, 2.35)):    # free pillars, pointed snow
        pillar(m, x, y, top=t, taper=.04)
        box(m, (x - .46, y - .46, t - .02), (x + .46, y + .46, t + .22), "stone", .05, .015)
        hat(m, x - .47, x + .47, y - .47, y + .47, t + .21, .46)
    p = P.Part("buhar_pools")
    pools = ((-3.5, -.5, 2.5, 4.5, ((-1, -1), (1, -1))), (2.5, 4.5, -3.0, .0, ((-1, -1), (-1, 1))))
    for x0, x1, y0, y1, cut in pools:
        basin(p, x0, x1, y0, y1, cut)
    top = P.flat(.46)
    p.snow(top, (-3.48, -3.16), (3.3, 4.4), .12, drip=.2, step=.2, ragged=.05)
    p.snow(top, (-2.2, -.9 - .4), (2.52, 2.82), .12, drip=.2, step=.2, ragged=.05)
    p.snow(top, (3.0, 4.4), (-.33, -.02), .12, drip=.2, step=.2, ragged=.05)
    p.snow(top, (2.52, 2.82), (-2.2, -1.1), .12, drip=.18, step=.2, ragged=.05)
    for x, y, a, b in ((-1.0, 4.2, .4, .22), (4.25, -2.75, .3, .2)):
        p.mound(top, x, y, a, b, .16)
    for x, y, a, b, h in ((-4.98, -3.95, .4, .7, .2), (-3.9, -5.1, .75, .32, .22), (1.0, -5.1, .6, .34, .18),
                          (-5.1, 1.0, .33, .6, .2), (4.95, -3.8, .3, .55, .25), (-3.8, 4.75, .5, .28, .3)):
        p.mound(P.flat(.01), x, y, a, b, h)
    absorb(m, p)
    for x, y in ((-4.7, -3.9), (1.2, -5.05), (-5.05, 1.3)):
        for i in range(4):
            t = r(0, math.tau)
            beam(m, V(x, y, .1), V(x + .24 * math.cos(t), y + .24 * math.sin(t), r(.4, .62)), .025, .025, "timber_dark", 0)
    return dict(sides=sides, doors=[], clear=[(-4.5, 2.4, -4.5, 2.4), (-.4, 4.4, .1, 4.4)],
                depth={"N": .5, "E": .5})


# ---------------------------------------------------------------- 23 yikik_hamam

def arch(m, s, c, zt=3.62, broken=0):
    """Round arch over a 2 m gap; nothing hangs below 2.3 m. broken drops voussoirs from the right."""
    n, spring = 8, 2.31

    def arc(i, rx, rz):
        t = math.pi * i / n
        return c - rx * math.cos(t), spring + rz * math.sin(t)

    for sg in (-1, 1):             # jambs
        z = 0
        for i, h in enumerate((.66, .56, .6, .49)):
            w = .56 if i % 2 else .44
            e = c + sg
            s.box(m, (e, e + sg * w), (z, z + h - .012), (0, -1), "stone" if rnd.random() < .8 else "stone_dark", .05, 0)
            z += h
    for i in range(n - broken):
        a, b = i + .03, i + .97
        ring = [arc(a, 1, .78), arc(b, 1, .78), arc(b, 1.44, 1.2), arc(a, 1.44, 1.2)]
        front = .04 if i % 3 == 1 else .0
        inner = B.inset2(ring, .045)
        pts = [s.p(x, z, front) for x, z in inner] + [s.p(x, z, -.045) for x, z in ring]
        pts += [s.p(x, z, -.955) for x, z in ring] + [s.p(x, z, -1 - front) for x, z in inner]
        faces = [(0, 1, 2, 3), (15, 14, 13, 12)]
        for j in range(3):
            faces += [(j * 4 + k, j * 4 + (k + 1) % 4, j * 4 + 4 + (k + 1) % 4, j * 4 + 4 + k) for k in range(4)]
        m.add(pts, faces, "stone_dark" if i % 4 == 2 else "stone")
        # masonry above the ring, stepping down towards the break
        e0, e1 = arc(i, 1.4, 1.16), arc(i + 1, 1.4, 1.16)
        t = zt - (.0, .06, .02, .0, .1, .04, .22, .4)[i]
        if t > max(e0[1], e1[1]) + .06:
            quad = [e0, e1, (e1[0], t), (e0[0], t)]
            m.add([s.p(x, z, d) for d in (-.07, -.93) for x, z in quad],
                  [(0, 1, 2, 3), (7, 6, 5, 4)] + [(k, k + 4, (k + 1) % 4 + 4, (k + 1) % 4) for k in range(4)], "stone")
    if broken:
        for i in (1, 3):
            x, z = arc(i, 1.44, 1.2)
            frost(m, rect(x - .25, x + .3, -.8, -.15), lambda u, d, z=z: s.p(u, z - .02, d), Z, .14, .3, .06)
    else:
        q = s.p(c - 1.3, 0, -.08), s.p(c + .75, 0, -.92)
        B.snow_cap(m, *sorted((q[0].x, q[1].x)), *sorted((q[0].y, q[1].y)), zt - .06, .22, .14, .2, .55, .3, .33)
    threshold(m, s, c - 1)


def ruin(m, s, a, b, tall, ends=(True, True)):
    """Broken stretch of the 1 m thick wall between a and b."""
    body = 2.3 if tall else .84
    s.box(m, (a + (.03 if ends[0] else -.05), b + (-.03 if ends[1] else .05)), (0, body if tall else .99), (-B.CORE, -1 + B.CORE), "stone_dark", 0)
    for f in (s, back(s)):
        stones(m, rect(a, b, 0, body), f.on(-B.CORE), f.n, .74 if tall else .6)
    for x, on in ((a, ends[0]), (b, ends[1])):
        if on:                     # toothed broken end
            z, i = 0, 0
            while z < body - .1:
                h = min(r(.4, .56), body - z)
                w = .42 if i % 2 else .26
                s.box(m, (x, x + (w if x == a else -w)), (z, z + h - .012), (-.01, -.99), "stone" if i % 3 else "stone_dark", .05, .025)
                z, i = z + h, i + 1
    k = max(1, round((b - a) / .9))
    for i in range(k):             # loose top course with uneven heights and its snow
        x0, x1 = a + (b - a) * i / k, a + (b - a) * (i + 1) / k
        if tall:
            h = body + r(.16, .52)
        else:
            h = r(1.03, 1.1)
        s.box(m, (x0 + .01, x1 - .012), (body - .02, h), (-.0, -1), "stone" if rnd.random() < .8 else "stone_dark", .06, .03)
        if rnd.random() < .85:
            frost(m, rect(x0 + .06, x1 - .05, -.93, -.07), lambda u, d, h=h: s.p(u, h - .03, d), Z, .2 if tall else .07, .3, .1)
        if tall and rnd.random() < .5:
            x = r(x0 + .2, x1 - .2)
            f = rnd.choice((s, back(s)))
            icicle(m, f.p(x, h - .08, .03), min(r(.2, .5), h - 2.3))


def yikik_hamam(m, _):
    W = D = 12
    plan = {"S": "TTTAATLLGGTT", "N": "TTBBTTTLGGLT", "E": "TTAATTTLGGLT", "W": "TLGGTTBBTTTT"}
    sides, doors = {}, []
    pave(m, -5, 5, -5, 5, "stone", 1.45)
    for name, line in plan.items():
        s = sides[name] = B.Side(name, W, D)
        i = 1
        while i < 11:
            j = i
            while j < 11 and line[j] == line[i]:
                j += 1
            a, b = i - 6, j - 6
            if line[i] in "AB":
                arch(m, s, a + 1, broken=4 if line[i] == "B" else 0)
                doors.append((s, a))
            elif line[i] == "G":
                threshold(m, s, a)
                doors.append((s, a))
            else:
                low, tall = line[i - 1] + line[j], line[i] == "T"
                ruin(m, s, a + (.42 if low[0] in "AB" else 0), b - (.42 if low[1] in "AB" else 0), tall,
                     tuple(c == "G" or tall and c == "L" for c in low))
                B.drift(m, s, a + .1, b - .1, 0, .26, .12)
            i = j
    for sx in (-1, 1):             # corner piers with the drawing's pointed snow
        for sy in (-1, 1):
            x, y, z = sx * 6, sy * 6, 0
            box(m, (x - sx * .08, y - sy * .08, 0), (x - sx * .95, y - sy * .95, 2.6), "stone_dark", 0)
            for i, h in enumerate((.72, .66, .7, .6 + (.22 if sx == sy else 0))):
                k = .0 if i % 2 == 0 else .03
                box(m, (x - sx * k, y - sy * k, z), (x - sx * (1.06 - k), y - sy * (1.06 - k), z + h - .012),
                    "stone_dark" if i == (1 if sx > 0 else 2) else "stone", .06, .02)
                z += h
            hat(m, *sorted((x - sx * .03, x - sx * 1.02)), *sorted((y - sy * .03, y - sy * 1.02)), z - .01, .44)
    # Inside: a broken cross wall, one standing pillar, and the old pool as a dark inlay.
    s = B.Side("S", W, D)
    s.o = V(0, 2, 0)
    ruin(m, s, -3, 0, False)
    ruin(m, s, -4, -3, True)
    pillar(m, 2.5, -2.5, top=2.2)
    box(m, (2.06, -2.94, 2.18), (2.94, -2.06, 2.42), "stone", .06, .05)
    hat(m, 2.08, 2.92, -2.92, -2.08, 2.41, .36)
    for x, y, a, b in ((-2, 1, -2.6, -2.3), (-2, 1, .5, .8), (-2.3, -2, -2.6, .8), (1, 1.3, -2.6, .8)):
        k = max(1, round(max(y - x, b - a) / .85))
        for i in range(k):
            f0, f1 = i / k, (i + 1) / k
            q = rect(x + (y - x) * f0, x + (y - x) * f1, a, b) if y - x > b - a else rect(x, y, a + (b - a) * f0, a + (b - a) * f1)
            tile(m, [V(*c, .012) for c in q], Z, .012, "stone", .012, .012)
    m.add([V(*c, .0205) for c in rect(-2, 1, -2.3, .5)], [(0, 1, 2, 3)], "stone_dark", ref=V(0, 0, -1))
    stones(m, rect(-2, 1, -2.3, .5), level(.0125), Z, .55, .0115, 0)
    p = P.Part("rubble")
    for x, y, a, h in ((-4.55, -4.5, .4, .42), (4.6, 4.45, .42, .5), (4.62, -4.55, .36, .34), (4.62, 1.5, .28, .26),
                       (-4.1, -4.7, .26, .22), (-3.5, 1.7, .3, .4), (-4.66, 4.6, .3, .32)):
        p.rock((x, y, 0), a, a * .85, h, "stone" if a > .3 else "stone_dark", 7)
        p.mound(P.flat(h * .84), x, y, a * .55, a * .45, .12)
    for x, y, a, b, h in ((-4.5, -1.05, .42, .7, .18), (1.0, -4.62, .9, .36, .2), (4.6, -.2, .36, .8, .2),
                          (-.5, 4.6, .8, .34, .2), (-1.4, 2.2 - .3, 1.0, .2, .2)):
        p.mound(P.flat(.0), x, y, a, b, h)
    absorb(m, p)
    B.sprig(m, sides["S"], -.28, 1.0, 5, tall=.9)
    B.sprig(m, sides["W"], 3.3, 1.1, 5, tall=.8)
    B.sprig(m, back(sides["N"]), -.9, 1.0, 4, tall=.8)
    return dict(sides=sides, doors=doors, clear=[(-4.0, 1.98, -4.2, .95), (3.02, 4.1, -4.2, .95), (.05, 4.2, .9, 4.2)], low=1.0, edge=.08)


# ---------------------------------------------------------------- 24 cardak

def cardak(m, _):
    W = 4
    pave(m, -1.7, 1.7, -1.7, 1.7, "stone", .7, .1)
    box(m, (-1.75, -1.75, 0), (1.75, 1.75, .1), "stone_dark", 0)
    for name in "NESW":
        s = B.Side(name, W, W)
        s.box(m, (-1.75, 1.75), (.05, 1.0), (-.14, -.22), "timber_dark", 0)
        for f in (s, None):
            q = s if f else shifted(back(s), .36 - 1)
            B.planks(m, rect(-1.7, 1.7, .2, .95), q.on(-.14), q.n, .3, .07)
        s.box(m, (-1.68, 1.68), (0, .26), (-.03, -.33), "timber", .035)
        s.box(m, (-1.68, 1.68), (.88, 1.08), (-.01, -.37), "timber", .04)
        B.drift(m, s, -1.6, 1.6, .24, .12, .09)
        p = P.Part("rail" + name)
        f = lambda u, v, h, s=s: s.p(u, 1.07 + h, v)  # noqa: E731
        cut = r(-.5, .5)
        for a, b in ((-1.62, cut - .22), (cut + .22, 1.62)):
            p.snow(f, (a, b), (-.33, -.05), .13, step=.2, drip=.13, lip=.03, ragged=.05)
        absorb(m, p)
        # bench along the inside
        s.box(m, (-1.6, 1.6), (.44, .53), (-.38, -.85), "timber", .03)
        for a in (-1.1, 0, 1.1):
            s.box(m, (a - .06, a + .06), (.1, .45), (-.42, -.8), "timber_dark", 0)
    for sx in (-1, 1):
        for sy in (-1, 1):
            x, y = sx * 1.99, sy * 1.99
            box(m, (x, y, 0), (x - sx * .4, y - sy * .4, 1.2), "timber", .045)
            box(m, (x - sx * .07, y - sy * .07, 1.15), (x - sx * .33, y - sy * .33, 2.68), "timber", .035)
            hat(m, *sorted((x - sx * .03, x - sx * .37)), *sorted((y - sy * .03, y - sy * .37)), 1.19, .07)
            c = V(x - sx * .2, y - sy * .2, 0)
            for d in (V(-sx, 0, 0), V(0, -sy, 0)):
                beam(m, c + Z * 2.12, c + d * .5 + Z * 2.6, .12, .13, "timber_dark", .02)
    # Boarded pyramid roof; every face keeps two snow fields and shows wood between them.
    E, z0, rise = 2.12, 2.72, 1.35
    apex = V(0, 0, z0 + rise)
    ring = [V(-E, -E, z0), V(E, -E, z0), V(E, E, z0), V(-E, E, z0)]
    m.add([*ring, apex], [(3, 2, 1, 0)] + [(i, (i + 1) % 4, 4) for i in range(4)], "timber_dark")
    for i in range(4):
        a, b = ring[i], ring[(i + 1) % 4]
        n = (b - a).cross(apex - a).normalized()
        mid = (a + b) / 2
        slope = apex - mid
        at = lambda u, v, a=a, b=b, mid=mid, slope=slope: mid + (b - a) / 2 * u + slope * v  # noqa: E731
        B.planks(m, [(-1, 0), (1, 0), (0, 1)], at, n, .28, .06)
        beam(m, a - Z * .1, b - Z * .1, .2, .3, "timber", .04)
        for poly in ([(-.93, .02), (-.22, .02), (-.12, .3), (-.1, .84), (-.5, .42)],
                     [(.0, .02), (.95, .02), (.5, .43), (.1, .84), (.08, .4)]):
            pts = []
            for q, w in zip(poly, poly[1:] + poly[:1]):
                k = max(1, round((at(*w) - at(*q)).length / .4))
                pts += [at(q[0] + (w[0] - q[0]) * j / k + r(-.03, .03), max(.0, q[1] + (w[1] - q[1]) * j / k + r(-.025, .025))) + n * .04
                        for j in range(k)]
            tile(m, pts, n, .17, "snow", 0, .06, .07)
        for j in range(5):
            u = r(-.9, .9)
            icicle(m, at(u, 0) + n * .05 + (mid - V(0, 0, mid.z)).normalized() * .06, r(.2, .42), .04)
    for q in ring:
        beam(m, q * 1.03 + V(0, 0, -.03 * z0 - .02), apex + Z * .04, .2, .16, "timber", .03)
    hat(m, -.2, .2, -.2, .2, z0 + rise + .1, .3)


# ---------------------------------------------------------------- 25 kuyu, 26 sauna_ficilari, 27 sadirvan

def course(p, n, r0, r1, z0, z1, mats, off=0.0, bevel=.035, jit=.02, batter=0.0, uneven=0.0, c=(0, 0)):
    """Ring of separate wedge stones between radii r0 and r1."""
    cuts = [math.tau * (i + off + p.j(uneven)) / n for i in range(n)]
    for i in range(n):
        a, b = cuts[i] + .012 / r1, cuts[(i + 1) % n] + (math.tau if i == n - 1 else 0) - .012 / r1
        t, outer = z1 - p.r.random() * jit, r1 - p.r.random() * jit
        p.hexa([Vector((c[0] + k * math.cos(q), c[1] + k * math.sin(q), z)) for z, k0, k1 in ((z0, r0, outer), (t, r0, outer - batter))
                for q, k in ((a, k0), (a, k1), (b, k1), (b, k0))], p.r.choice(mats), bevel)


def polar(z, c=(0, 0)):
    """Snow mapping round a rim: u metres along a 1 m radius, v radius, h height."""
    return lambda u, v, h: Vector((c[0] + v * math.cos(u), c[1] + v * math.sin(u), z + h))


def arc_snow(p, a0, a1, v0, v1, z, h, drip=.2, step=.2, ragged=.03):
    """Thick snow with drips on part of a round rim (angles in radians)."""
    k = (v0 + v1) / 2
    f = polar(z)
    p.snow(lambda u, v, q: f(u / k, v, q), (a0 * k, a1 * k), (v0, v1), h, step=step, drip=drip, ragged=ragged)


def bucket(p, x, y, z, rad=.17, h=.3):
    n = 10
    for i in range(n):
        a, b = math.tau * i / n + .02, math.tau * (i + 1) / n - .02
        p.hexa([Vector((x + k * math.cos(q), y + k * math.sin(q), zz)) for zz, k0, k1 in ((z, .1, rad * .86), (z + h, rad - .035, rad))
                for q, k in ((a, k0), (a, k1), (b, k1), (b, k0))], "timber", 0)
    p.cone((x, y, z + .02), (x, y, z + h * .8), rad * .8, rad * .9, n, "timber_dark")
    for t in (.18, .7):
        k = rad * (.88 + .12 * t)
        p.lathe([(k - .02, z + h * t), (k + .014, z + h * t), (k + .016, z + h * t + .045), (k - .02, z + h * t + .045)], n, "metal",
                P.Matrix.Translation((x, y, 0)))


def kuyu(m, _):
    p = P.Part("kuyu")
    two = ("stone", "stone", "stone", "stone_dark")
    p.lathe([(1.0, 0), (1.36, 0), (1.36, .95), (1.0, .95)], 20, "stone_dark")
    course(p, 11, 1.02, 1.5, 0, .36, two, .2, uneven=.1, batter=.03, bevel=.045)
    course(p, 10, 1.02, 1.44, .36, .73, two, .6, uneven=.14, batter=.02, bevel=.05)
    course(p, 9, .98, 1.5, .73, 1.08, ("stone",), .1, uneven=.07, bevel=.05)
    pool(p, [Vector((1.0 * math.cos(math.tau * i / 14), 1.0 * math.sin(math.tau * i / 14), 0)) for i in range(14)], .74)
    for a0, a1, v0, v1 in ((2.2, 3.0, 1.0, 1.47), (3.35, 4.05, 1.12, 1.48), (4.5, 5.0, 1.02, 1.3), (5.5, 6.75, 1.03, 1.48), (1.0, 1.7, 1.0, 1.46)):
        arc_snow(p, a0, a1, v0, v1, 1.065, .15, ragged=.08)
    for t in (.3, 1.3, 2.7, 3.9, 5.1):
        p.mound(P.flat(0), 1.2 * math.cos(t), 1.2 * math.sin(t), .42, .42, .22)
    # Two posts, windlass, gable of thick boards with the ridge from post to post.
    for x in (-1, 1):
        p.box(sorted((x * .82, x * 1.18)), (-.19, .19), (.7, 1.2), "stone", .035)
        p.box(sorted((x * .88, x * 1.11)), (-.13, .13), (1.15, 2.72), "timber", .03)
        for y in (-1, 1):
            p.sweep([(x * 1.0, y * .08, 1.82), (x * 1.0, y * .62, 2.24)], .11, .12, "timber_dark")
        p.sweep([(x * 1.0, -.86, 2.17), (x * 1.0, .02, 2.8)], .16, .17, "timber_dark", .02)
        p.sweep([(x * 1.0, .86, 2.17), (x * 1.0, -.02, 2.8)], .16, .17, "timber_dark", .02)
    p.sweep([(-1.38, 0, 2.62), (1.38, 0, 2.62)], .2, .2, "timber", .03)
    p.cone((-1.22, 0, 1.62), (1.22, 0, 1.62), .06, .06, 7, "timber_dark")
    p.cone((-.32, 0, 1.62), (.32, 0, 1.62), .125, .125, 9, "cloth")
    p.sweep([(1.2, 0, 1.62), (1.24, .0, 1.32)], .05, .05, "metal")
    p.sweep([(1.22, 0, 1.33), (1.44, .0, 1.33)], .05, .05, "timber")
    p.sweep([(.1, -.12, 1.6), (.1, -.12, 1.24)], .035, .035, "cloth")
    bucket(p, .1, -.12, .9, .2, .3)
    p.sweep([(-.09, -.12, 1.17), (.1, -.12, 1.3), (.29, -.12, 1.17)], .03, .03, "metal")
    for y in (-1, 1):
        n = Vector((0, y * .582, .813))
        down = Vector((0, y * .813, -.582))
        for i in range(3):
            a0, a1 = .02 + i * .36, .4 + i * .36
            x = 1.4 + p.j(.06)
            c = Vector((0, 0, 2.86)) + n * (.02 + .035 * (2 - i))
            p.hexa([Vector((sx, 0, 0)) + c + down * a + n * h for h in (0, .075) for sx, a in ((-x, a0), (x, a0), (x, a1), (-x, a1))], "timber", .02)
        f = lambda u, v, h, n=n, down=down: Vector((u, 0, 2.86)) + n * (.15 + h) + down * v  # noqa: E731
        parts = ((-1.34, .1, .0, .98), (.35, 1.34, .0, .74)) if y < 0 else ((-1.34, 1.34, .0, .9),)
        for a, b, v0, v1 in parts:
            p.snow(f, (a, b), (v0, v1), .2, step=.24, drip=.12, ragged=.12)
    p.snow(lambda u, v, h: Vector((u, v, 2.99 + h)), (-1.36, 1.3), (-.16, .16), .2, step=.22, drip=.16, ragged=.04)
    for x, l in ((-1.1, .3), (-.5, .22), (.7, .34), (1.15, .2)):
        p.icicle((x, -.9, 2.24 + l * .1), l, .03)
    bucket(p, -.62, 1.12, 1.07, .19, .3)
    absorb(m, p)


def barrel(p, x, y, rad, h, n=18, turn=0.0):
    levels = [(t, 1 - .11 * (2 * t - 1) ** 2) for t in (0, .22, .5, .78, 1)]
    for i in range(n):
        a, b = math.tau * i / n + turn, math.tau * (i + 1) / n + turn
        gap, out = .012 / rad, rad * p.r.uniform(.982, 1)
        top = p.j(.018)
        verts = []
        for t, k in levels:
            z = h * t + (top if t == 1 else 0)
            for q, rr in ((a + gap, out * k - .1), (a + gap, out * k), (b - gap, out * k), (b - gap, out * k - .1)):
                verts.append((x + rr * math.cos(q), y + rr * math.sin(q), z))
        m = len(levels)
        faces = [(0, 1, 2, 3), tuple(range(4 * m - 4, 4 * m))]
        for j in range(m - 1):
            faces += [(j * 4 + k, j * 4 + (k + 1) % 4, j * 4 + 4 + (k + 1) % 4, j * 4 + 4 + k) for k in range(4)]
        p.add(verts, faces, "timber" if p.r.random() < .8 else "timber_dark")
    at = P.Matrix.Translation((x, y, 0))
    core_ = [(rad * k - .05, h * t) for t, k in levels]
    core_[-1] = (core_[-1][0], h - .16)
    p.lathe([(.05, 0), *core_, (.05, h - .16)], n, "timber_dark", at)
    for t in (.1, .34, .7):
        k = 1 - .11 * (2 * t - 1) ** 2
        z = h * t
        p.lathe([(rad * k - .04, z), (rad * k + .025, z), (rad * k + .03, z + .1), (rad * k - .04, z + .1)], n, "metal", at)
        for i in range(0, n, 3):
            q = math.tau * (i + .5) / n + turn
            c = Vector((x + (rad * k + .015) * math.cos(q), y + (rad * k + .015) * math.sin(q), z + .05))
            p.box((c.x - .025, c.x + .025), (c.y - .025, c.y + .025), (c.z - .025, c.z + .025), "stone_dark", 0, 0)
    # Faceted snow heaped inside the rim.
    rows, verts, faces = 11, [], []
    for k, z0, z1 in ((.86, h - .2, h - .2), (.84, h + .0, h + .05), (.5, h + .1, h + .26)):
        for i in range(rows):
            q = math.tau * (i + p.j(.2)) / rows
            s = rad * k * (p.r.uniform(.8, 1.1) if k == .5 else 1)
            verts.append((x + s * math.cos(q), y + s * math.sin(q), p.r.uniform(z0, z1)))
    verts.append((x + p.j(.12), y + p.j(.12), h + .3))
    faces = [tuple(range(rows))]
    for i in range(rows):
        b = (i + 1) % rows
        for j in range(2):
            faces += [(j * rows + i, j * rows + b, (j + 1) * rows + b), (j * rows + i, (j + 1) * rows + b, (j + 1) * rows + i)]
        faces.append((2 * rows + i, 2 * rows + b, 3 * rows))
    p.add(verts, faces, "snow")


def sauna_ficilari(m, _):
    p = P.Part("sauna")
    spots = ((-1.4, .88, 1.07, 2.4), (.02, -.9, 1.07, 2.32), (1.41, .9, 1.07, 2.46))
    for i, (x, y, rad, h) in enumerate(spots):
        barrel(p, x, y, rad, h, turn=i * .3)
    # Snow banked high between the barrels closes the gaps; skirts lie round the feet.
    for x, y, rad, _h in spots:
        p.mound(P.flat(0), x, y, rad * 1.22, rad * 1.22, .34, 13)
    for x, y, a, b, h in ((0, 1.0, .62, .85, 1.15), (-1.0, -.35, .6, .5, .85), (1.05, -.35, .6, .5, .9),
                          (-.72, .05, .34, .34, 1.15), (.75, .05, .34, .34, 1.15)):
        p.mound(P.flat(0), x, y, a, b, h, 10)
    absorb(m, p)


def sadirvan(m, _):
    p = P.Part("sadirvan")
    n = 10
    p.lathe([(1.36, 0), (1.86, 0), (1.86, .5), (1.76, .98), (1.36, .98)], n, "stone_dark")
    two = ("stone", "stone", "stone_dark")
    course(p, n, 1.4, 2.0, 0, .4, two, 0, batter=.03, bevel=.04, jit=0)
    course(p, n, 1.4, 1.97, .4, .56, ("stone",), 0, bevel=.03, jit=.0)
    course(p, n, 1.36, 1.8, .56, .8, two, 0, bevel=.03, jit=.01)
    course(p, n, 1.34, 1.93, .8, 1.09, ("stone",), 0, bevel=.05, jit=.012)
    pool(p, [Vector((1.44 * math.cos(math.tau * i / n), 1.44 * math.sin(math.tau * i / n), 0)) for i in range(n)], .84)
    # Column: stepped foot, eight-sided shaft of facets, capital with a snow dome and long icicles.
    def octo(profile, mat, k=10, bevel=0.0, spin=0.0):
        pts = [[Vector((rad * math.cos(math.tau * i / k + spin), rad * math.sin(math.tau * i / k + spin), z)) for i in range(k)] for rad, z in profile]
        verts = [q for row in pts for q in row]
        faces = [tuple(range(k)), tuple(range(len(verts) - k, len(verts)))]
        faces += [(j * k + i, j * k + (i + 1) % k, (j + 1) * k + (i + 1) % k, (j + 1) * k + i) for j in range(len(pts) - 1) for i in range(k)]
        p.add(verts, faces, mat, bevel)
    octo([(.68, .5), (.68, 1.0), (.62, 1.08)], "stone", bevel=.015)
    octo([(.55, 1.07), (.55, 1.22), (.5, 1.28)], "stone_dark")
    f = lambda i: math.tau * i / 10  # noqa: E731
    for lo, hi, r0, r1 in ((1.27, 1.98, .49, .455), (1.98, 2.62, .452, .42), (2.62, 3.02, .418, .4)):
        octo([(r0 - .02, lo - .01), (r0, lo + .02), (r1, hi - .02), (r1 - .02, hi)], "stone")
    octo([(.41, 3.0), (.52, 3.1), (.54, 3.16)], "stone_dark")
    octo([(.62, 3.14), (.66, 3.19), (.66, 3.48), (.6, 3.54)], "stone", bevel=.0)
    rows, verts = 12, []
    for k, z in ((.56, 3.5), (.665, 3.46), (.62, 3.64), (.42, 3.82)):
        for i in range(rows):
            q = math.tau * i / rows
            drop = p.r.uniform(.0, .22) if k == .665 and i % 2 else 0
            verts.append((k * p.r.uniform(.97, 1.03) * math.cos(q), k * p.r.uniform(.97, 1.03) * math.sin(q), z - drop + p.j(.02)))
    verts.append((.04, -.03, 3.93))
    faces = [tuple(range(rows))]
    for i in range(rows):
        b = (i + 1) % rows
        for j in range(3):
            faces += [(j * rows + i, j * rows + b, (j + 1) * rows + b), (j * rows + i, (j + 1) * rows + b, (j + 1) * rows + i)]
        faces.append((3 * rows + i, 3 * rows + b, 4 * rows))
    p.add(verts, faces, "snow")
    for i in range(13):
        q = math.tau * (i + p.j(.3)) / 13
        p.icicle((.655 * math.cos(q), .655 * math.sin(q), 3.42), p.r.uniform(.25, .75), .045)
    # Thick broken snow on both rims, icicles below it.
    for a0, a1, v0, v1 in ((.1, .75, 1.4, 1.93), (1.2, 1.75, 1.45, 1.92), (2.3, 3.0, 1.38, 1.93), (3.45, 3.9, 1.5, 1.93),
                           (4.25, 4.6, 1.38, 1.8), (5.1, 5.75, 1.42, 1.93)):
        arc_snow(p, a0, a1, v0, v1, 1.075, .15, drip=.3, step=.19, ragged=.07)
    for a0, a1 in ((.5, 1.0), (1.9, 2.4), (3.0, 3.35), (4.1, 4.5), (4.75, 5.1), (5.7, 6.1)):
        arc_snow(p, a0, a1, 1.74, 1.93, .55, .13, drip=.24, step=.15, ragged=.0)
        q = (a0 + a1) / 2
        for d in (-.1, .06):
            p.icicle((1.9 * math.cos(q + d), 1.9 * math.sin(q + d), .5), p.r.uniform(.2, .38), .035)
    for q, k in ((2.4, .3), (.35, .5)):
        p.mound(P.flat(1.06), .57 * math.cos(q), .57 * math.sin(q), .2, .2, .13)
    for x, y, a in ((-.95, -.35, .2), (.9, .55, .17), (.55, -1.0, .13)):
        p.rock((x, y, .74), a, a * .85, .3, "stone", 6)
    for t in (.6, 2.0, 3.3, 4.4, 5.5):
        p.mound(P.flat(0), 1.7 * math.cos(t), 1.7 * math.sin(t), .5, .42, .2)
    absorb(m, p)


# ---------------------------------------------------------------- checks, preview

PARTS = {
    "han": (han, 11, 14), "soyunma_evi": (soyunma_evi, 5, 9), "kazan_dairesi": (kazan_dairesi, 7, 7),
    "degirmen": (degirmen, 6, 7), "kizak_ahiri": (kizak_ahiri, 5, 9), "buhar_avlusu": (buhar_avlusu, 11, 11),
    "yikik_hamam": (yikik_hamam, 12, 12), "cardak": (cardak, 4, 4), "kuyu": (kuyu, 3, 3),
    "sauna_ficilari": (sauna_ficilari, 5, 4), "sadirvan": (sadirvan, 4, 4),
}


def check(key, W, D, walls, roof, info):
    verts = walls.v + roof.v
    for p in verts:
        assert p.z > -1e-4, f"{key}: below ground {p}"
        assert p.z >= 2.2 or abs(p.x) <= W / 2 + 1e-4 and abs(p.y) <= D / 2 + 1e-4, f"{key}: outside footprint {p}"
    tree = BVHTree.FromPolygons(verts, walls.f + [tuple(i + len(walls.v) for i in f) for f in roof.f])

    def clear(a, b, what):
        lo, hi = [min(q) for q in zip(a, b)], [max(q) for q in zip(a, b)]
        corners = [V(*(hi[k] if (i >> k) & 1 else lo[k] for k in range(3))) for i in range(8)]
        assert not tree.overlap(BVHTree.FromPolygons(corners, B.PLAIN)), f"{key}: {what} blocked"
        inside = [p for p in verts if all(lo[k] < p[k] < hi[k] for k in range(3))]
        assert not inside, f"{key}: {what} blocked at {inside[0]}"

    info = info or {}
    doors = info.get("doors", [])
    for s, g in doors:             # 2 m wide, 2.3 m high, half a metre beyond both faces
        clear(s.p(g + .002, .03, .5), s.p(g + 1.998, 2.299, -1.5), f"door at {tuple(round(c, 1) for c in s.p(g + 1, 0, 0))}")
    for x0, x1, y0, y1 in info.get("clear", []):
        clear(V(x0 + .002, y0 + .002, .03), V(x1 - .002, y1 - .002, 2.2), f"floor {x0, x1, y0, y1}")
    edge = info.get("edge", .02)    # ruined jambs are chipped, so they get a few centimetres
    for name, s in info.get("sides", {}).items():       # no peepholes in the walls outside the doors
        a = .1 - s.half
        while a < s.half - .09:
            if not any(q.name == s.name and (q.o - s.o).length < .01 and g - edge < a < g + 2 + edge for q, g in doors):
                z = .05
                while z < info.get("low", 2.2):
                    assert tree.ray_cast(s.p(a, z, .5), -s.n, .5 + info.get("depth", {}).get(name, 1.0))[0], \
                        f"{key}: hole in {name} wall at a={a:.2f} z={z:.2f}"
                    z += .215
            a += .117
    solid = ""
    if not info:                   # obstacles: share of level rays below 1 m that are stopped
        hits = []
        for span, at, way in ((W, lambda t, z: V(t, -9, z), V(0, 1, 0)), (D, lambda t, z: V(-9, t, z), V(1, 0, 0))):
            hits += [tree.ray_cast(at(span * (i / 40 - .5) * .9, .03 + .97 * k / 20), way)[0] is not None for i in range(41) for k in range(21)]
        solid = f", solid below 1 m {100 * sum(hits) / len(hits):.1f}%"
    pts = [p for p in walls.v if p.z < 2.2]
    size = [max(p[k] for p in pts) - min(p[k] for p in pts) for k in (0, 1)]
    count = B.triangles(walls), B.triangles(roof)
    print(f"KIT {key}: {sum(count)} tris (body {count[0]}, roof {count[1]}), base {size[0]:.2f} x {size[1]:.2f} m, "
          f"top {max(p.z for p in verts):.2f} m, {len(doors)} openings clear{solid}", flush=True)
    assert sum(count) < (15000 if info else 6000), f"{key}: {sum(count)} triangles"


def preview(models, out, px):
    """Per part: concept, model from the south-west, and the roof lifted off (or the far side)."""
    scene = bpy.context.scene
    world = scene.world = bpy.data.worlds.new("Studio")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (.62, .72, .9, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = .5
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
    sun.data.energy, sun.data.angle, sun.data.color = 2.3, .05, (1, .93, .84)
    sun.rotation_euler = (math.radians(46), 0, math.radians(-15))
    scene.collection.objects.link(sun)
    bpy.ops.mesh.primitive_plane_add(size=300, location=(0, 0, -.004))
    mat = bpy.data.materials.new("ground")
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (.42, .45, .5, 1)
    bpy.context.object.data.materials.append(mat)
    body = B.Mesh()                # 1.75 m scale figure
    B.lathe(body, V(0, 0, 0), [(.16, 0), (.27, .9), (.24, 1.4), (.1, 1.45), (.14, 1.55), (.13, 1.7), (.05, 1.75)], "cloth", 8)
    man = bpy.data.objects.new("man", bpy.data.meshes.new("man"))
    man.data.from_pydata(body.v, [], body.f)
    scene.collection.objects.link(man)
    camera = scene.camera = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    camera.data.type, camera.data.clip_end = "ORTHO", 500
    scene.collection.objects.link(camera)
    text = bpy.data.objects.new("label", bpy.data.curves.new("label", "FONT"))
    text.data.align_x, text.parent = "CENTER", camera
    ink = bpy.data.materials.new("ink")
    ink.diffuse_color = (0, 0, 0, 1)
    ink.use_nodes = True
    ink.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (.01, .01, .02, 1)
    text.data.materials.append(ink)
    scene.collection.objects.link(text)
    scene.render.engine = "CYCLES"
    scene.cycles.samples, scene.cycles.use_denoising = 24, True
    scene.view_settings.view_transform = "Standard"
    scene.render.resolution_x = scene.render.resolution_y = px
    across = 2 if px < 900 else 1
    rows = math.ceil(len(models) / across)
    page = np.ones((rows * px, across * 3 * px, 4), np.float32)
    temp = Path(tempfile.mkdtemp()) / "tile.png"

    def paste(path, row, col):
        image = bpy.data.images.load(str(path))
        image.scale(px, px)
        buffer = np.empty(px * px * 4, np.float32)
        image.pixels.foreach_get(buffer)
        bpy.data.images.remove(image)
        page[(rows - 1 - row) * px:(rows - row) * px, col * px:(col + 1) * px] = buffer.reshape(px, px, 4)

    for i, (key, (obj, lid)) in enumerate(models.items()):
        row, col = i // across, i % across * 3
        paste(THEME / "img" / f"{key}.jpg", row, col)
        _, W, D = PARTS[key]
        for k, (o, q) in models.items():
            o.hide_render = k != key
            if q:
                q.hide_render = k != key
        for shot in (0, 1):
            if shot and lid:
                lid.hide_render = True
            far = shot and not lid or FAR
            away = V(-1 if not far else 1, -1 if not far else 1, 1.5 if shot and lid else .95).normalized()
            turn = away.to_track_quat("Z", "Y")
            shown = [obj] + ([lid] if lid and not shot else [])
            seen = [turn.inverted() @ v.co for o in shown for v in o.data.vertices]
            lo, hi = (Vector(f(c[a] for c in seen) for a in range(3)) for f in (min, max))
            size = max(hi.x - lo.x, hi.y - lo.y) * 1.16 + (0 if lid else 1.3)
            camera.data.ortho_scale = size
            camera.rotation_euler = turn.to_euler()
            camera.location = turn @ ((lo + hi) / 2 - V(0, size * .03, 0)) + away * 60
            man.location = V(-W / 2 - .45, -D / 2 - .45, 0)
            if not lid:            # beside the small parts, not in front of them
                man.location = V(-W / 2 - .3, D / 2 + .3, 0) * (-1 if far else 1)
            text.data.body = f"{17 + list(PARTS).index(key)} {key}" + ("" if not shot else " (roof hidden)" if lid else " (far side)")
            text.data.size = size * .05
            text.location = (0, -size * .48, -5)
            scene.render.filepath = str(temp)
            bpy.ops.render.render(write_still=True)
            paste(temp, row, col + 1 + shot)
    result = bpy.data.images.new("page", page.shape[1], page.shape[0])
    result.pixels.foreach_set(page.ravel())
    result.filepath_raw, result.file_format = str(out), "PNG"
    result.save()
    print("preview", out, flush=True)


def main():
    only = [a for a in sys.argv[sys.argv.index("--") + 1:] if a != "--far"] if "--" in sys.argv else []
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    mats = {name: B.material(name) for name in B.COLORS}
    models = {}
    for key, (build, W, D) in PARTS.items():
        if only and key not in only:
            continue
        rnd.seed(key)
        walls, roof = B.Mesh(), B.Mesh()
        walls.size = roof.size = W, D
        info = build(walls, roof)
        try:
            check(key, W, D, walls, roof, info)
        except AssertionError as error:      # a quick look still shows the broken part
            if not only:
                raise
            print("FAILED", error, flush=True)
        obj = B.to_object(walls, key, mats)
        lid = B.to_object(roof, f"roof_{key}", mats) if roof.f else None
        if lid:
            lid.parent = obj
        models[key] = obj, lid
    if not only:
        for key, (obj, lid) in models.items():
            B.export(key, obj, lid)
    preview(models, Path(tempfile.gettempdir()) / "kaplica_more_look.png" if only else THEME / "more_opus.png", 900 if only else 560)


if __name__ == "__main__":
    main()
