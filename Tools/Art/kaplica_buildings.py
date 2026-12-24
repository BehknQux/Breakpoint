"""Kaplica buildings, walls and gate: builds the FBXs and the preview sheet.

blender -b --factory-startup -P Tools/Art/kaplica_buildings.py [-- key ...]
With keys given, only those are built and no FBX is written (quick look).
"""

import math
import random
import sys
import tempfile
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

ROOT = Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "Assets" / "Resources" / "Winter" / "Kaplica"
PREVIEW = ROOT / ".claude" / "themes" / "kaplica" / "models_buildings.png"
COLORS = {
    "stone": "#6f6a72", "stone_dark": "#4b4752", "timber": "#7a5541", "timber_dark": "#52382c",
    "roof": "#8a7f86", "snow": "#e8edf7", "ice": "#b9dcef", "cloth": "#cfc4ae",
    "glow": "#ffc46b", "leaf": "#5d7049", "metal": "#8d8f99",
}
NAMES = list(COLORS)
Z = Vector((0, 0, 1))
H = 2.5        # wall height
FACE = 0.10    # stone faces sit this far inside the footprint; corners and frames reach it
CORE = 0.18    # dark mortar behind the stones
rnd = random.Random(0)


def V(*c):
    return Vector(c)


def r(a, b):
    return rnd.uniform(a, b)


# ---------------------------------------------------------------- mesh pieces

class Mesh:
    def __init__(self):
        self.v, self.f, self.m = [], [], []

    def add(self, verts, faces, mat, ref=None, hidden=()):
        """Append one piece and wind it outwards (signed volume around ref).
        Hidden faces close the piece for that test but are not kept."""
        verts = [Vector(p) for p in verts]
        ref = ref if ref is not None else sum(verts, Vector()) / len(verts)
        volume = 0
        for f in [*faces, *hidden]:
            for i in range(1, len(f) - 1):
                a, b, c = (verts[k] - ref for k in (f[0], f[i], f[i + 1]))
                volume += a.dot(b.cross(c))
        if volume < 0:
            faces = [tuple(reversed(f)) for f in faces]
        base = len(self.v)
        self.v += verts
        self.f += [tuple(base + i for i in f) for f in faces]
        self.m += [NAMES.index(mat)] * len(faces)


def cube_points(lo, hi, bev):
    points = []
    for i in range(8):
        s = [(i >> k) & 1 for k in range(3)]
        for axis in range(3):
            points.append(Vector([(hi[k] if s[k] else lo[k])
                                  + (0 if k == axis else (-bev if s[k] else bev))
                                  for k in range(3)]))
    return points


def hull_faces(points):
    bm = bmesh.new()
    verts = [bm.verts.new(p) for p in points]
    bm.verts.index_update()
    bmesh.ops.convex_hull(bm, input=verts)
    faces = [tuple(v.index for v in f.verts) for f in bm.faces]
    bm.free()
    return faces


BEVELED = hull_faces(cube_points((0, 0, 0), (1, 1, 1), 0.1))
PLAIN = [(0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5)]


def box(m, lo, hi, mat, bev=0.04, jit=0.0, at=lambda x, y, z: V(x, y, z)):
    lo, hi = [min(p) for p in zip(lo, hi)], [max(p) for p in zip(lo, hi)]
    if bev:
        pts, faces = cube_points(lo, hi, min(bev, 0.45 * min(b - a for a, b in zip(lo, hi)))), BEVELED
        # Jitter only pulls corners inwards, so a box never outgrows its bounds.
        mid = [(a + b) / 2 for a, b in zip(lo, hi)]
        for i in range(8):
            push = [r(0, jit) for _ in range(3)]
            for p in pts[i * 3:i * 3 + 3]:
                for k in range(3):
                    p[k] += push[k] if p[k] < mid[k] else -push[k]
    else:
        pts = [V(*(hi[k] if (i >> k) & 1 else lo[k] for k in range(3))) for i in range(8)]
        faces = PLAIN
    m.add([at(*p) for p in pts], faces, mat)


def beam(m, p0, p1, w, h, mat="timber", bev=0.03, up=Z):
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    length = d.length
    d.normalize()
    side = d.cross(up if abs(d.dot(up)) < 0.98 else V(0, 1, 0)).normalized()
    top = side.cross(d)
    box(m, (0, -w / 2, -h / 2), (length, w / 2, h / 2), mat, bev,
        at=lambda x, y, z: p0 + d * x + side * y + top * z)


def inset(pts, n, k):
    out = []
    for i, p in enumerate(pts):
        a = n.cross((p - pts[i - 1]).normalized())
        b = n.cross((pts[(i + 1) % len(pts)] - p).normalized())
        out.append(p + (a + b) * (k / max(0.5, 1 + a.dot(b))))
    return out


def tile(m, pts, n, h, mat, gap=0.018, cham=0.04, apex=0.0):
    """A separate stone, plank or slab lying on a surface with normal n."""
    pts = [Vector(p) for p in pts]
    pts = [p for i, p in enumerate(pts) if (p - pts[i - 1]).length > 0.05]
    if len(pts) < 3:
        return
    area = sum(((pts[i] - pts[0]).cross(pts[(i + 1) % len(pts)] - pts[0]) for i in range(len(pts))),
               Vector()).dot(n)
    if abs(area) < 0.03:
        return
    if area < 0:
        pts.reverse()
    count = len(pts)
    base = inset(pts, n, gap)
    top = [p + n * h for p in inset(pts, n, gap + cham)]
    faces = [(i, (i + 1) % count, count + (i + 1) % count, count + i) for i in range(count)]
    verts = base + top
    if apex:
        c = sum(top, Vector()) / count
        verts.append(c + n * apex + (top[rnd.randrange(count)] - c) * 0.35)
        faces += [(count + i, count + (i + 1) % count, 2 * count) for i in range(count)]
    else:
        faces.append(tuple(range(count, 2 * count)))
    m.add(verts, faces, mat, ref=sum(pts, Vector()) / count - n * 0.05)


def clip(poly, px, py, nx, ny):
    """Keep the part of a 2D polygon where (p - P) . N <= 0."""
    out = []
    for i, b in enumerate(poly):
        a = poly[i - 1]
        da = (a[0] - px) * nx + (a[1] - py) * ny
        db = (b[0] - px) * nx + (b[1] - py) * ny
        if (da <= 0) != (db <= 0):
            t = da / (da - db)
            out.append((a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t))
        if db <= 0:
            out.append(b)
    return out


def rubble(poly, size):
    """Irregular stone outlines (Voronoi cells) filling a convex 2D polygon."""
    xs, ys = zip(*poly)
    x0, x1, y0, y1 = min(xs), max(xs), min(ys), max(ys)
    rows = max(1, round((y1 - y0) / size))
    cols = max(1, round((x1 - x0) / (size * 1.25)))
    dx, dy = (x1 - x0) / cols, (y1 - y0) / rows
    seeds = [(x0 + (c + (0.25 if j % 2 else 0.75) + r(-.24, .24)) * dx,
              y0 + (j + 0.5 + r(-.27, .27)) * dy) for j in range(rows) for c in range(cols)]
    for a in seeds:
        cell = list(poly)
        for b in seeds:
            if a is not b and cell:
                cell = clip(cell, (a[0] + b[0]) / 2, (a[1] + b[1]) / 2, b[0] - a[0], b[1] - a[1])
        if len(cell) > 2:
            yield cell


def stones(m, poly, at, n, size, h=0.08, apex=0.018):
    for cell in rubble(poly, size):
        tile(m, [at(*p) for p in cell], n, h * r(0.8, 1.0),
             "stone_dark" if rnd.random() < 0.14 else "stone", apex=apex)


def planks(m, poly, at, n, width, h=0.05, mat="timber", vertical=True):
    k = 0 if vertical else 1
    lo, hi = min(p[k] for p in poly), max(p[k] for p in poly)
    count = max(1, round((hi - lo) / width))
    for i in range(count):
        a, b = lo + (hi - lo) * i / count, lo + (hi - lo) * (i + 1) / count
        n0, n1 = ((-1, 0), (1, 0)) if vertical else ((0, -1), (0, 1))
        strip = clip(clip(poly, a, a, *n0), b, b, *n1)
        if len(strip) > 2:
            tile(m, [at(*p) for p in strip], n, h * r(0.75, 1.0), mat, gap=0.01, cham=0.018)


def sheet(m, top, bottom, mat, wrap=False):
    """Closed slab between two equally sized point grids; triangulated for facets."""
    rows, cols = len(top), len(top[0])
    offset = rows * cols
    verts = [p for row in top for p in row] + [p for row in bottom for p in row]
    faces = []
    for i in range(rows if wrap else rows - 1):
        for j in range(cols - 1):
            a, b = i * cols + j, (i + 1) % rows * cols + j
            if (i + j) % 2:
                faces += [(a, b, b + 1), (a, b + 1, a + 1)]
            else:
                faces += [(a, b, a + 1), (b, b + 1, a + 1)]
            faces.append((a + offset, a + 1 + offset, b + 1 + offset, b + offset))
        for j, flip in ((0, False), (cols - 1, True)):
            a, b = i * cols + j, (i + 1) % rows * cols + j
            f = (a, a + offset, b + offset, b)
            faces.append(tuple(reversed(f)) if flip else f)
    if not wrap:
        for i, flip in ((0, True), (rows - 1, False)):
            for j in range(cols - 1):
                a = i * cols + j
                f = (a, a + offset, a + 1 + offset, a + 1)
                faces.append(tuple(reversed(f)) if flip else f)
    m.add(verts, faces, mat)


def lip(m, path, outs, th, closed=False, drop=0.2, drip=0.34, step=0.33, icicles=0.3, zmin=2.24):
    """Soft snow edge with drips along a snow slab's rim, plus icicles."""
    pts, dirs = [], []
    for i in range(len(path) if closed else len(path) - 1):
        a, b = path[i], path[(i + 1) % len(path)]
        n = max(1, round((b - a).length / step))
        for k in range(n):
            pts.append(a.lerp(b, k / n))
            dirs.append(outs[i].lerp(outs[(i + 1) % len(path)], k / n).normalized())
    if not closed:
        pts.append(path[-1])
        dirs.append(outs[-1])
    verts, faces, until = [], [], rnd.randrange(1, 4)
    for i, (p, o) in enumerate(zip(pts, dirs)):
        fall, until = drop * r(0.75, 1.1), until - 1
        if until <= 0:
            fall, until = drop + drip * r(0.35, 1.0), rnd.randrange(3, 6)
            if rnd.random() < icicles:
                root = p + o * 0.05 - Z * (fall - 0.1)
                length = min(r(0.25, 0.6), root.z - zmin)
                if length > 0.12:
                    ring = [root + V(math.cos(a), math.sin(a), 0) * 0.055
                            for a in (0.3, 1.87, 3.44, 5.01)]
                    m.add(ring + [root - Z * length], [(0, 1, 2, 3)] +
                          [(k, (k + 1) % 4, 4) for k in range(4)], "ice")
        low = p + o * r(0.05, 0.09) - Z * fall
        low.z = max(low.z, zmin)
        verts += [p, p + o * r(0.08, 0.13) - Z * th * 0.35, low, p - o * 0.12 - Z * (th + 0.04)]
    count, buried = len(pts), []
    for i in range(count if closed else count - 1):
        for k in range(4):
            a, b = i * 4 + k, i * 4 + (k + 1) % 4
            c, d = (i + 1) % count * 4 + (k + 1) % 4, (i + 1) % count * 4 + k
            side = faces if k < 3 else buried     # the fourth side is inside the snow slab
            side += [(a, b, c), (a, c, d)] if (i + k) % 2 else [(a, b, d), (b, c, d)]
    if not closed:
        faces += [(3, 2, 1, 0), tuple(range(count * 4 - 4, count * 4))]
    m.add(verts, faces, "snow", hidden=buried)


def snow_cap(m, x0, x1, y0, y1, z, th=0.16, drop=0.12, drip=0.12, cell=0.5, icicles=0, step=0.24):
    """Lumpy snow on a flat, axis-aligned top."""
    nx, ny = (max(2, round(d / cell)) for d in (x1 - x0, y1 - y0))
    top, bottom = [], []
    for i in range(nx + 1):
        row, low = [], []
        for j in range(ny + 1):
            rim = i in (0, nx) or j in (0, ny)
            x, y = x0 + (x1 - x0) * i / nx, y0 + (y1 - y0) * j / ny
            low.append(V(x, y, z - 0.03))
            if rim:
                row.append(V(x, y, z + th * r(0.5, 0.75)))
            else:
                row.append(V(x + r(-.1, .1), y + r(-.1, .1), z + th * r(0.9, 1.45)))
        top.append(row)
        bottom.append(low)
    sheet(m, top, bottom, "snow")
    ring = ([(i, 0) for i in range(nx)] + [(nx, j) for j in range(ny)]
            + [(i, ny) for i in range(nx, 0, -1)] + [(0, j) for j in range(ny, 0, -1)])
    outs = [V((i == nx) - (i == 0), (j == ny) - (j == 0), 0).normalized() for i, j in ring]
    lip(m, [top[i][j] for i, j in ring], outs, th * 0.6, True, drop, drip, step, icicles)


def lathe(m, center, profile, mat, sides=10):
    verts = [center + V(rad * math.cos(math.tau * i / sides), rad * math.sin(math.tau * i / sides), z)
             for rad, z in profile for i in range(sides)]
    rings = len(profile)
    faces = [tuple(range(sides)), tuple(reversed(range((rings - 1) * sides, rings * sides)))]
    for k in range(rings - 1):
        for i in range(sides):
            a, b = k * sides + i, k * sides + (i + 1) % sides
            faces.append((b, a, a + sides, b + sides))
    m.add(verts, faces, mat)


# ---------------------------------------------------------------- wall frames

class Side:
    """One side of a W x D footprint: a runs east or north, d is metres outwards."""

    def __init__(self, name, W, D):
        self.name = name
        self.ns = name in "NS"
        self.half = (W if self.ns else D) / 2
        sign = 1 if name in "NE" else -1
        self.n = V(0, sign, 0) if self.ns else V(sign, 0, 0)
        self.u = V(1, 0, 0) if self.ns else V(0, 1, 0)
        self.o = self.n * ((D if self.ns else W) / 2)

    def door(self, offset):
        return -self.half + offset if self.ns else self.half - offset - 2

    def p(self, a, z, d):
        return self.o + self.u * a + self.n * d + Z * z

    def box(self, m, a, z, d, mat, bev=0.04, jit=0.0):
        box(m, (a[0], z[0], d[0]), (a[1], z[1], d[1]), mat, bev, jit, at=self.p)

    def on(self, d):
        return lambda a, z: self.p(a, z, d)


def rect(a0, a1, b0, b1):
    return [(a0, b0), (a1, b0), (a1, b1), (a0, b1)]


def drift(m, side, a0, a1, z=0.0, height=0.26, back=FACE + 0.03):
    """Snow blown against the foot of a wall; stays inside the footprint."""
    n = max(2, round((a1 - a0) / 0.4))
    verts, faces = [], []
    for i in range(n + 1):
        a = a0 + (a1 - a0) * i / n
        tall = height * r(0.35, 1.2) * (0.35 if i in (0, n) else 1)
        verts += [side.p(a, z, -r(0, 0.012)), side.p(a, z + tall * 0.55, -r(0.02, 0.035)),
                  side.p(a, z + tall, -back), side.p(a, z, -back)]
    for i in range(n):
        for k in range(4):
            b = i * 4
            faces.append((b + k, b + (k + 1) % 4, b + 4 + (k + 1) % 4, b + 4 + k))
    faces += [(3, 2, 1, 0), tuple(range(n * 4, n * 4 + 4))]
    m.add(verts, faces, "snow")


def spans(side, gaps, margin=0.0, pad=0.0):
    """Solid stretches of a wall between its door gaps."""
    edges = [-side.half + margin]
    for g in sorted(gaps):
        edges += [g - pad, g + 2 + pad]
    edges.append(side.half - margin)
    return [(a, b) for a, b in zip(edges[::2], edges[1::2]) if b - a > 0.05]


def quoins(m, W, D, heights, mats=("stone", "stone_dark"), long=0.85, short=0.55):
    for sx in (-1, 1):
        for sy in (-1, 1):
            x, y = sx * (W / 2 - .08), sy * (D / 2 - .08)     # closes the seams between courses
            box(m, (x, y, 0), (x - sx * .4, y - sy * .4, H - .1), "stone_dark", 0)
            z = 0
            for i, h in enumerate(heights):
                a, b = (long, short) if (i + (sx * sy > 0)) % 2 else (short, long)
                x, y = sx * W / 2, sy * D / 2
                box(m, (x, y, z), (x - sx * a, y - sy * b, z + h - 0.02 * (i < len(heights) - 1)),
                    mats[rnd.random() < 0.25], 0.05, 0.02)
                z += h


def stone_walls(m, W, D, doors, cell=0.72, inner=1.05, jamb=0.28):
    sides = {}
    for name in "NESW":
        s = sides[name] = Side(name, W, D)
        gaps = s.gaps = [s.door(o) for o in doors.get(name, ())]
        for a, b in spans(s, gaps, CORE if s.ns else 0.9, 0.03):
            s.box(m, (a, b), (0, H - 0.07), (-CORE, -0.93), "stone_dark", 0)
        for a, b in spans(s, gaps, 0.5, jamb):
            stones(m, rect(a, b, 0, H), s.on(-CORE), s.n, cell)
        for a, b in spans(s, gaps, 1.0, jamb):
            stones(m, rect(a, b, 0, H), s.on(-0.93), -s.n, inner, 0.07, 0)
        for a, b in spans(s, gaps, FACE if s.ns else 1.0, 0.0):
            stones(m, rect(a, b, -1, -FACE), lambda x, y: s.p(x, H - 0.07, y), Z, 0.9, 0.065, 0)
        for a, b in spans(s, gaps, 0.86, jamb + 0.02):
            drift(m, s, a, b)
    quoins(m, W, D, (0.6, 0.48, 0.5, 0.44, 0.48))
    return sides


def timber_door(m, s, a):
    """Post and lintel frame; the 2 m gap stays completely clear below 2.3 m."""
    for x0, x1 in ((a - 0.3, a), (a + 2, a + 2.3)):
        for d in ((0, -0.32), (-0.7, -1)):
            s.box(m, (x0, x1), (0.16 if d[0] == 0 else 0, 2.3), d, "timber", 0.03)
        s.box(m, (x0, x1), (0, 0.17), (0, -0.34), "stone", 0.03)
    s.box(m, (a - 0.05, a + 2.05), (2.3, H - 0.03), (-0.2, -0.8), "timber_dark", 0)
    s.box(m, (a - 0.42, a + 2.42), (2.3, H + 0.02), (0.05, -0.32), "timber", 0.04)
    s.box(m, (a - 0.3, a + 2.3), (2.3, H), (-0.72, -1), "timber", 0.03)


def floor(m, W, D, sides, mat, size=1.0):
    """2 cm deep floor finish, including the thresholds; nothing to trip on."""
    x, y = W / 2 - 0.95, D / 2 - 0.95
    m.add([V(-x, -y, .004), V(x, -y, .004), V(x, y, .004), V(-x, y, .004)], [(0, 1, 2, 3)],
          "stone_dark" if mat == "stone" else "timber_dark", ref=V(0, 0, -1))
    lay = (lambda poly, at: stones(m, poly, at, Z, size, 0.016, 0)) if mat == "stone" else (
        lambda poly, at: planks(m, poly, at, Z, 0.5, 0.016, vertical=False))
    lay(rect(-x, x, -y, y), lambda a, b: V(a, b, 0.004))
    for s in sides.values():
        for g in s.gaps:
            for i in range(3):
                tile(m, [s.p(a, 0.003, d) for a, d in
                         rect(g + i * 2 / 3, g + (i + 1) * 2 / 3, -1, -0.02)], Z, 0.016, "stone")


def window(m, s, a, z=1.0, w=1.1, h=0.95):
    s.box(m, (a - w / 2, a + w / 2), (z, z + h), (-0.12, -0.2), "stone_dark", 0)
    for x in (a - w / 2, a + w / 2):
        s.box(m, (x - 0.08, x + 0.08), (z, z + h), (-0.01, -0.2), "timber", 0.02)
    s.box(m, (a - 0.035, a + 0.035), (z, z + h), (-0.06, -0.14), "timber_dark", 0)
    s.box(m, (a - w / 2, a + w / 2), (z + h / 2 - .03, z + h / 2 + .03), (-0.07, -0.14), "timber_dark", 0)
    s.box(m, (a - w / 2 - .2, a + w / 2 + .2), (z + h, z + h + .18), (0, -0.2), "timber", 0.03)
    s.box(m, (a - w / 2 - .16, a + w / 2 + .16), (z - .16, z), (0, -0.2), "timber", 0.03)
    drift(m, s, a - w / 2 - .1, a + w / 2 + .1, z, 0.12, 0.12)


def lantern(m, p, n, size=1.0):
    k = size
    beam(m, p + Z * 0.36 * k - n * 0.05, p + Z * 0.36 * k + n * 0.2 * k, 0.06, 0.06, "metal", 0)
    c = p + n * 0.18 * k
    lathe(m, c, [(0.10 * k, -0.16 * k), (0.135 * k, 0.16 * k)], "glow", 6)
    lathe(m, c, [(0.06 * k, -0.25 * k), (0.13 * k, -0.2 * k), (0.12 * k, -0.15 * k)], "stone_dark", 6)
    lathe(m, c, [(0.19 * k, 0.15 * k), (0.17 * k, 0.2 * k), (0.05 * k, 0.33 * k)], "stone_dark", 6)


# ---------------------------------------------------------------- gable roofs

def gable(m, T, S, t0, t1, zr, tan, th=0.3, ends=(True, True), cuts=None, cell=1.15, icicles=0.4, zmin=2.24):
    """Deck + thick snow over a gable. T maps (across, along, z); cuts leave room for cross gables:
    {side: [(t from, t to, how far down the slope still reaches)]}."""
    cuts = cuts or {}
    marks = sorted({t0, t1, *(t for c in cuts.values() for a, b, _ in c for t in (a, b))})
    nodes = []
    for a, b in zip(marks, marks[1:]):
        n = max(1, round((b - a) / cell))
        nodes += [a + (b - a) * k / n for k in range(n)]
    nodes.append(t1)
    crest = {t: r(0.75, 1.15) for t in nodes}
    origin = T(0, 0, 0)
    lumps = {}                     # neighbouring pieces share their border nodes

    def out(s, t):
        return (T(s, t, 0) - origin).normalized()

    for sg in (-1, 1):
        cut = sorted(cuts.get(sg, []))
        pieces, at = [], t0
        for a, b, reach in cut:
            pieces += [(at, a, S, True), (a, b, reach, False)]
            at = b
        pieces.append((at, t1, S, True))
        for a, b, reach, eave in pieces:
            deck = [[T(sg * s, t, zr - tan * s) for s in (0, reach)] for t in (a, b)]
            sheet(m, deck, [[p - Z * 0.14 for p in row] for row in deck], "roof")
            use = [t for t in nodes if a - 1e-6 <= t <= b + 1e-6]
            top, low = [], []
            for t in use:
                rim_t = (t == t0) - (t == t1)
                row, base = [], []
                fr = [0, 0.3, 0.64, 1] if reach > 2 else [0, 0.52, 1]
                for j, f in enumerate(fr):
                    inner = 0 < j < len(fr) - 1
                    ds, dt, lump = lumps.setdefault((sg, t, j), (r(-0.1, 0.1), r(-0.3, 0.3), r(0.55, 1.6)))
                    s, tt = f * (S if inner else reach), t
                    if inner:
                        s += ds * S
                        if t not in marks:
                            tt += dt * cell
                    height = crest[t] if j == 0 else lump if inner else 0.8
                    if rim_t:
                        height = min(height, 0.9)
                    base.append(T(sg * s, tt, zr - tan * s - 0.03))
                    if j == len(fr) - 1 and eave:
                        s += 0.04
                    row.append(T(sg * s, tt - 0.04 * rim_t, zr - tan * (s if inner else f * reach)
                                 + th * height))
                top.append(row)
                low.append(base)
            sheet(m, top, low, "snow")
            path, outs = [], []
            if a == t0 and ends[0]:
                path += top[0][:-1]
                outs += [out(0, -1)] * (len(top[0]) - 1)
            if eave:
                path += [row[-1] for row in top]
                eave_outs = [out(sg, 0)] * len(top)
                if a == t0 and ends[0]:
                    eave_outs[0] = out(sg, -1)
                if b == t1 and ends[1]:
                    eave_outs[-1] = out(sg, 1)
                outs += eave_outs
            if b == t1 and ends[1]:
                path += list(reversed(top[-1][:-1]))
                outs += [out(0, 1)] * (len(top[-1]) - 1)
            if path:
                lip(m, path, outs, th * 0.8, icicles=icicles, zmin=zmin)


def gable_front(m, T, hw, S, t, t_edge, zb, zr, tan, tie=0.3, king=True, plank=0.42, fascia=0.32):
    """Planked gable triangle, tie beam, king post and the heavy rake beams at the roof edge."""
    sign = 1 if t_edge > t else -1
    n = (T(0, sign, 0) - T(0, 0, 0)).normalized()
    under = zr - 0.14
    side_z = max(zb, under - tan * hw)
    poly = [(-hw, zb), (hw, zb), (hw, side_z), (0, under), (-hw, side_z)]
    back = [T(s, t - 0.12 * sign, z) for s, z in poly]
    front = [T(s, t - 0.04 * sign, z) for s, z in poly]
    k = len(poly)
    m.add(back + front, [tuple(range(k)), tuple(reversed(range(k, 2 * k)))]
          + [((i + 1) % k, i, k + i, k + (i + 1) % k) for i in range(k)], "timber_dark")
    planks(m, poly, lambda s, z: T(s, t - 0.04 * sign, z), n, plank)
    if tie:
        beam(m, T(-hw - 0.1, t + 0.04 * sign, zb + tie / 2), T(hw + 0.1, t + 0.04 * sign, zb + tie / 2),
             0.24, tie, bev=0.035)
    if king:
        beam(m, T(0, t + 0.05 * sign, zb), T(0, t + 0.05 * sign, under - 0.05), 0.24, 0.2)
    for sg in (-1, 1):
        z0 = under - fascia * 0.45
        beam(m, T(-sg * 0.05, t_edge - 0.1 * sign, z0), T(sg * (S + 0.03), t_edge - 0.1 * sign, z0 - tan * S),
             0.18, fascia, bev=0.035)


# ---------------------------------------------------------------- the parts

def kaplica_evi(m, roof):
    W, D = 12, 8
    sides = stone_walls(m, W, D, DOORS["kaplica_evi"])
    floor(m, W, D, sides, "timber")
    for s in sides.values():
        for g in s.gaps:
            timber_door(m, s, g)
    window(m, sides["S"], -3.0)
    window(m, sides["S"], 4.4, w=0.9)
    window(m, sides["N"], -3.2)
    window(m, sides["N"], 0.4)
    for name in "EW":
        for a in (-1.6, 1.6):
            window(m, sides[name], a)

    def T(s, t, z):
        return V(t, s, z)

    S, tan, zr = 4.42, 0.88, 6.55
    south, north = 2.0, 4.0        # cross gables sit over the two doors
    gable(roof, T, S, -6.45, 6.45, zr, tan, 0.34, cuts={
        -1: [(south - 2.2, south + 2.2, 3.8)], 1: [(north - 1.75, north + 1.75, 3.8)]})
    for sg in (-1, 1):
        gable_front(roof, T, 3.95, S, sg * 5.93, sg * 6.45, H, zr, tan, tie=0.34)
        for s in (-1, 1):          # struts either side of the king post
            beam(roof, T(s * 1.7, sg * 5.97, H + .3), T(s * 0.1, sg * 5.97, H + 2.1), 0.18, 0.18)
        beam(roof, T(0, sg * 5.7, zr - 0.42), T(0, sg * 6.52, zr - 0.42), 0.34, 0.34, "timber_dark")
        for s in (-1, 1):
            beam(roof, T(s * 3.86, sg * 5.6, H + 0.17), T(s * 3.86, sg * 6.4, H + 0.17), 0.3, 0.32, "timber_dark")
    for sg, cx, half in ((-1, south, 2.2), (1, north, 1.75)):
        for a, b in ((-5.9, cx - half + .2), (cx + half - .2, 5.9)):
            beam(roof, V(a, sg * 3.86, H + 0.17), V(b, sg * 3.86, H + 0.17), 0.26, 0.32)

        def C(s, t, z, cx=cx, sg=sg):
            return V(cx + s, sg * t, z)

        slope = 1.05
        top = zr - tan * S + slope * half
        gable(roof, C, half, (zr - top) / tan - 0.5, 4.62, top, slope, 0.28, ends=(False, True), cell=0.9, zmin=2.52)
        gable_front(roof, C, half - 0.28, half, 3.95, 4.62, H, top, slope, tie=0.26)
        beam(roof, C(0, 3.7, top - 0.4), C(0, 4.7, top - 0.4), 0.28, 0.28, "timber_dark")
    for sg, cx in ((-1, -3.0), (1, -2.4)):
        def C(s, t, z, cx=cx, sg=sg):
            return V(cx + s, sg * t, z)

        top, slope, half, front = 5.55, 1.2, 1.1, 3.05
        gable(roof, C, half, 0.6, front + 0.35, top, slope, 0.24, ends=(False, True), cell=0.8, icicles=0)
        base = zr - tan * front
        gable_front(roof, C, 0.86, half, front, front + 0.35, base, top, slope, tie=0, king=False,
                    plank=0.3, fascia=0.22)
        o = front + 0.03
        for x in (-0.24, 0.24):
            box(roof, (cx + x - .2, sg * o, base + .42), (cx + x + .2, sg * (o + .05), base + .92), "stone_dark", 0)
        for x in (-0.48, 0, 0.48):
            box(roof, (cx + x - .05, sg * o, base + .34), (cx + x + .05, sg * (o + .1), base + .95), "timber", .015)
        for z in (.34, .94):
            box(roof, (cx - .6, sg * o, base + z), (cx + .6, sg * (o + .13), base + z + .12), "timber", .02)


def tas_kulube(m, roof):
    W, D = 10, 9
    sides = stone_walls(m, W, D, DOORS["tas_kulube"], cell=0.88)
    floor(m, W, D, sides, "stone", 1.3)
    for s in sides.values():
        for g in s.gaps:
            timber_door(m, s, g)
            # The door leaf stands open, flat against the wall beside the gap.
            a = g - 1.95
            planks(m, rect(a, a + 1.6, 0.08, 2.15), s.on(-FACE - 0.01), s.n, 0.32, 0.075)
            for z in (0.45, 1.75):
                s.box(m, (a + 0.75, a + 1.62), (z - .05, z + .05), (-0.002, -0.06), "metal", 0)
            s.box(m, (a + .12, a + .2), (1.0, 1.3), (0, -0.06), "metal", 0)
    for name in "EW":
        window(m, sides[name], 0, w=1.0, h=0.75)
    X, Y, c0, rise = W / 2 + 0.42, D / 2 + 0.42, 2.78, 0.86

    def top(x, y):
        return c0 + rise * (2 - abs(x) / X - abs(y) / Y)

    grid = [[V(x, y, top(x, y)) for y in (-Y, 0, Y)] for x in (-X, 0, X)]
    sheet(roof, grid, [[p - Z * 0.14 for p in row] for row in grid], "roof")
    n, th = 8, 0.36
    snow, low = [], []
    for i in range(n + 1):
        row, base = [], []
        for j in range(n + 1):
            x, y = -X + 2 * X * i / n, -Y + 2 * Y * j / n
            rim = i in (0, n) or j in (0, n)
            base.append(V(x, y, top(x, y) - 0.05))
            if not rim:
                x, y = x + r(-.4, .4), y + r(-.4, .4)
            row.append(V(x * (1.008 if rim else 1), y * (1.008 if rim else 1),
                         top(min(max(x, -X), X), min(max(y, -Y), Y)) + th * (0.75 if rim else r(0.6, 1.55))))
        snow.append(row)
        low.append(base)
    sheet(roof, snow, low, "snow")
    ring = ([(i, 0) for i in range(n)] + [(n, j) for j in range(n)]
            + [(i, n) for i in range(n, 0, -1)] + [(0, j) for j in range(n, 0, -1)])
    lip(roof, [snow[i][j] for i, j in ring],
        [V((i == n) - (i == 0), (j == n) - (j == 0), 0).normalized() for i, j in ring],
        th * 0.7, True, drop=0.2, drip=0.26, icicles=0.25)
    for s in sides.values():
        L, edge = s.half, (Y if s.ns else X)
        full = X if s.ns else Y

        def under(a, d=0.0, s=s):
            p = s.p(a, 0, d)
            return top(p.x, p.y) - 0.15

        poly = [(-L + .1, H), (L - .1, H), (L - .1, under(L - .1)), (0, under(0)), (-L + .1, under(L - .1))]
        k = len(poly)
        roof.add([s.p(a, z, d) for d in (-CORE, -0.6) for a, z in poly],
                 [tuple(range(k)), tuple(reversed(range(k, 2 * k)))]
                 + [((i + 1) % k, i, k + i, k + (i + 1) % k) for i in range(k)], "stone_dark")
        stones(roof, poly, s.on(-CORE), s.n, 0.75)
        d = edge - (s.o.length) - 0.1
        for sg in (-1, 1):
            beam(roof, s.p(-sg * 0.04, under(0, d) - .13, d), s.p(sg * (full + 0.02), under(full, d) - .13, d),
                 0.2, 0.34, bev=0.04)
            a = sg * L * 0.55
            beam(roof, s.p(a, under(a) - .2, -0.3), s.p(a, under(a) - .2, d + .02), 0.3, 0.28, "timber_dark")
    # Chimney
    z = top(0, 0)
    for i, (h, half) in enumerate(((0.75, 0.8), (0.75, 0.68))):
        box(roof, (-half, -half, z - .3), (half, half, z - .3 + h), "stone", 0.05, 0.03)
        z += h - 0.02
    z -= 0.3
    for sx, sy, w, d in ((-1, 0, .42, 1.8), (1, 0, .42, 1.8), (0, -1, .98, .42), (0, 1, .98, .42)):
        cx, cy = sx * 0.69, sy * 0.69
        box(roof, (cx - w / 2, cy - d / 2, z), (cx + w / 2, cy + d / 2, z + .4), "stone", 0.04)
        snow_cap(roof, cx - w / 2 + .03, cx + w / 2 - .03, cy - d / 2 + .03, cy + d / 2 - .03, z + .39,
                 0.14, 0.09, 0.06, 0.6)
    box(roof, (-.5, -.5, z), (.5, .5, z + .08), "stone_dark", 0)


def cloth(m, s, a0, a1, z0, z1, d, amp=0.035):
    """Hanging cloth on a pole, creased, with a ragged hem."""
    n = max(3, round((a1 - a0) / 0.3))
    front = []
    for i in range(n + 1):
        a = a0 + (a1 - a0) * i / n
        sag = 0.09 * math.sin(math.pi * i / n)
        front.append([s.p(a, z1 - sag, d), s.p(a, (z0 + z1) / 2, d + r(-amp, amp)),
                      s.p(a, z0 + r(-0.04, 0.05), d + amp * (1 if i % 2 else -1))])
    sheet(m, front, [[p - s.n * 0.025 for p in row] for row in front], "cloth")
    beam(m, s.p(a0 - .15, z1 + .02, d - .01), s.p(a1 + .15, z1 + .02, d - .01), 0.05, 0.05, "timber_dark", 0)
    for a in (a0 + .04, a1 - .04):
        s.box(m, (a - .03, a + .03), (z1 - .1, z1 + .09), (d + .025, d - .04), "timber", 0)


def cay_evi(m, roof):
    W, D = 9, 10
    niche = (-2.3, 2.3)
    sides = {}
    for name in "NESW":
        s = sides[name] = Side(name, W, D)
        gaps = s.gaps = [s.door(o) for o in DOORS["cay_evi"].get(name, ())]
        posts = []
        for a, b in spans(s, gaps, 0.15 if s.ns else 0.8, 0.03):
            if name == "S":
                s.box(m, (a, b), (0, 1.05), (-0.22, -0.95), "timber_dark", 0)
                s.box(m, (a, b), (1.0, H - .02), (-0.72, -0.95), "timber_dark", 0)
                for x0, x1 in ((a, niche[0]), (niche[1], b)):
                    s.box(m, (x0, x1), (1.0, H - .025), (-0.22, -0.74), "timber_dark", 0)
            else:
                s.box(m, (a, b), (0, H - (.02 if s.ns else .03)), (-0.22, -0.95), "timber_dark", 0)
            planks(m, rect(max(a, -s.half + 1), min(b, s.half - 1), 0, H - .2), s.on(-0.95), -s.n, 0.5)
            s.box(m, (max(a, -s.half + 1), min(b, s.half - 1)), (H - .22, H), (-0.7, -1), "timber", 0.03)
        for a, b in spans(s, gaps, 0.0, 0.0):
            count = max(1, round((b - a) / 2.4))
            posts += [a + (b - a) * i / count for i in range(count + 1)]
            # Stone footing, one block per metre or so, with snow lying on it.
            blocks = max(1, round((b - a) / 1.1))
            for i in range(blocks):
                x0, x1 = a + (b - a) * i / blocks, a + (b - a) * (i + 1) / blocks
                s.box(m, (x0, x1 - .015), (0, 0.24 + r(-.01, .02)), (0, -0.3), rnd.choice(("stone", "stone", "stone_dark")), .035, .015)
            drift(m, s, a + .04, b - .04, 0.22, 0.16, 0.21)
            la, lb = max(a + .02, -s.half + .2), min(b - .02, s.half - .2)
            planks(m, rect(la, lb, 0.24, 1.0), s.on(-0.22), s.n, 0.42)
            for x0, x1 in ([(la, niche[0]), (niche[1], lb)] if name == "S" else [(la, lb)]):
                planks(m, rect(x0, x1, 1.15, 2.3), s.on(-0.22), s.n, 0.42)
            s.box(m, (la, lb), (0.98, 1.16), (-0.06, -0.3), "timber", 0.03)
            end = .06 if s.ns else .49
            s.box(m, (a + (end if a < -s.half + .1 else .02), b - (end if b > s.half - .1 else .02)),
                  (2.26, H), (-0.06, -0.5), "timber", 0.035)
        if name == "S":
            posts = [-s.half, niche[0] - .15, niche[1] + .15, s.half]
        for a in posts:
            corner = abs(abs(a) - s.half) < .01
            if corner and not s.ns:
                continue
            door_l, door_r = any(abs(a - g) < .01 for g in gaps), any(abs(a - g - 2) < .01 for g in gaps)
            if corner:
                x = a - math.copysign(0.21, a)
                s.box(m, (x - .18, x + .18), (0.22, H - .012), (-0.03, -0.42), "timber", 0.04)
            elif door_l or door_r:
                x0, x1 = (a - .28, a) if door_l else (a, a + .28)
                for d in ((-0.02, -0.4), (-0.66, -1)):
                    s.box(m, (x0, x1), (0.0 if d[0] < -.5 else .22, 2.3), d, "timber", 0.03)
                s.box(m, (x0, x1), (0, .26), (0, -0.42), "stone", 0.03)
            else:
                s.box(m, (a - .14, a + .14), (0.22, 2.3), (-0.04, -0.3), "timber", 0.03)
        for g in gaps:
            s.box(m, (g - .05, g + 2.05), (2.3, H - .02), (-0.2, -0.8), "timber_dark", 0)
            s.box(m, (g - .4, g + 2.4), (2.3, H + .02), (0.04, -0.34), "timber", 0.04)
            s.box(m, (g - .28, g + 2.28), (2.3, H + .012), (-0.71, -1), "timber", 0.03)
    floor(m, W, D, sides, "timber")
    s = sides["S"]                 # serving counter cut into the thick front wall
    s.box(m, (niche[0], niche[1]), (1.0, 1.12), (-0.02, -0.74), "timber", 0.03)
    planks(m, rect(*niche, 1.1, 2.3), s.on(-0.72), s.n, 0.42, 0.04)
    cloth(m, s, -2.2, 0.35, 1.5, 2.3, -0.045)
    base = s.p(1.3, 1.12, -0.4)
    lathe(m, base, [(.2, 0), (.2, .05), (.09, .1), (.09, .2), (.2, .28), (.255, .42), (.265, .56),
                    (.22, .66), (.24, .69), (.17, .77), (.06, .83)], "metal", 12)
    lathe(m, base, [(.07, .8), (.055, 1.0), (.085, 1.02), (.085, 1.09)], "timber_dark", 8)
    for sg in (-1, 1):
        for p, q in (((.2, .58), (.36, .6)), ((.36, .6), (.35, .4)), ((.35, .4), (.22, .34))):
            beam(m, base + V(sg * p[0], 0, p[1]), base + V(sg * q[0], 0, q[1]), .04, .04, "metal", 0)
    beam(m, base + V(0, -.2, .3), base + V(0, -.36, .27), .05, .05, "metal", 0)
    for a in (.45, .68, 1.85, 2.05):
        lathe(m, s.p(a, 1.12, -.3 - r(0, .12)), [(.045, 0), (.07, .11)], "metal", 6)
    for a, z, w in ((-.55, 1.12, .3), (-.5, 1.27, .24), (-1.1, 1.12, .24)):
        s.box(m, (a - w, a + w), (z, z + .15), (-.25, -.6), "cloth", .04, .03)
    cloth(m, sides["E"], 1.5, 3.1, 1.25, 2.2, -0.05)
    cloth(m, sides["W"], -2.9, -1.4, 1.25, 2.2, -0.05)
    cloth(m, sides["N"], -1.0, 1.0, 1.25, 2.2, -0.05)

    def T(a, t, z):
        return V(a, t, z)

    S, tan, zr = 4.95, 0.55, 5.55
    gable(roof, T, S, -5.55, 5.55, zr, tan, 0.36)
    for sg in (-1, 1):
        gable_front(roof, T, 4.4, S, sg * 4.86, sg * 5.55, H, zr, tan, tie=0.28)
        for a in (-2.2, 2.2):
            beam(roof, T(a, sg * 4.9, H + .2), T(a, sg * 4.9, zr - .2 - tan * 2.2), .2, .18)
        for a in (-4.3, 0, 4.3):
            z = zr - .32 - tan * abs(a)
            beam(roof, T(a, sg * 4.6, z), T(a, sg * 5.62, z), .3, .3, "timber_dark")
    for sg in (-1, 1):
        beam(roof, V(sg * 4.3, -4.9, H + .15), V(sg * 4.3, 4.9, H + .15), .28, .3)
        for i in range(6):         # rafter tails
            y = -4.4 + i * 1.76
            z = zr - .23 - tan * 3.9
            beam(roof, V(sg * 3.9, y, z), V(sg * 4.92, y, z - tan * 1.02), .16, .16, "timber_dark")


def hamam(m, roof):
    W, D = 14, 16
    sides = stone_walls(m, W, D, DOORS["hamam"], cell=0.92, inner=1.6, jamb=0.42)
    floor(m, W, D, sides, "stone", 1.7)
    portals = []
    for s in sides.values():
        for g in s.gaps:
            portals.append((s, g + 1))
            for sg in (-1, 1):
                z = 0
                for i, h in enumerate((0.7, 0.62, 0.62, 0.56)):
                    w = 0.52 if i % 2 else 0.44
                    edge = g if sg < 0 else g + 2
                    s.box(m, (edge, edge + sg * w), (z, z + h - .015 * (i < 3)), (0, -1), "stone", 0.05)
                    z += h
    # Flat roof around the drum: coping stones, broken where the portals rise.
    top0 = H + 0.27
    box(roof, (-W / 2 + .4, -D / 2 + .4, H + .01), (W / 2 - .4, D / 2 - .4, top0 - .04), "stone_dark", 0)
    P = 1.52                       # portal half width
    for s in sides.values():
        cuts = [c for q, c in portals if q is s]
        for a, b in ([(-s.half, cuts[0] - P), (cuts[0] + P, s.half)]):
            k = max(1, round((b - a) / 2.1))
            for i in range(k):
                x0, x1 = a + (b - a) * i / k, a + (b - a) * (i + 1) / k
                past = .14 if s.ns else -.8      # north and south stones own the corners
                x0 -= past * (x0 == -s.half)
                x1 += past * (x1 == s.half)
                s.box(roof, (x0, x1 - .015), (H, top0), (.14, -.8), "stone", 0)
    # Snow on that flat roof, one stretch between every two portals, wrapping the corner.
    where = {q.name: c for q, c in portals}
    hx, hy = W / 2 + .12, D / 2 + .12
    stretches = [
        [(where["N"] + P, hy), (hx, hy), (hx, where["E"] + P)],
        [(hx, where["E"] - P), (hx, -hy), (where["S"] + P, -hy)],
        [(where["S"] - P, -hy), (-hx, -hy), (-hx, where["W"] - P)],
        [(-hx, where["W"] + P), (-hx, hy), (where["N"] - P, hy)],
    ]
    for path in stretches:
        pts = []
        for (ax, ay), (bx, by) in zip(path, path[1:]):
            k = max(1, round(math.hypot(bx - ax, by - ay) / 1.1))
            pts += [(ax + (bx - ax) * i / k, ay + (by - ay) * i / k) for i in range(k)]
        pts.append(path[-1])
        outs, top, low = [], [], []
        for x, y in pts:
            on_x, on_y = abs(abs(x) - hx) < 1e-6, abs(abs(y) - hy) < 1e-6
            outs.append(V(math.copysign(on_x, x), math.copysign(on_y, y), 0).normalized())
            row, base = [], []
            for j, f in enumerate((1, .9, .78, .66)):
                rim = j == 0
                jx, jy = (0, 0) if rim else (r(-.15, .15), r(-.15, .15))
                row.append(V(x * f + jx, y * f + jy, top0 + (.17 if rim else r(.2, .42) + .05 * j)))
                base.append(V(x * f, y * f, top0 - .05))
            top.append(row)
            low.append(base)
        sheet(roof, top, low, "snow")
        lip(roof, [row[0] for row in top], outs, .18, drop=.2, drip=.24, icicles=.35, step=.5)
    # Portals: arch ring, spandrels, glowing lunette, cap with snow.
    for s, c in portals:
        n, zt = 7, 3.74

        def arc(i, rx, rz):
            t = math.pi * i / n
            return c - rx * math.cos(t), H + rz * math.sin(t)

        for i in range(n):
            key = i == n // 2
            a, b = i + .03, i + .97
            front = .07 if key else .02
            grow = .06 if key else 0
            ring = [arc(a, 1, .72), arc(b, 1, .72), arc(b, 1.47, 1.12 + grow), arc(a, 1.47, 1.12 + grow)]
            pts = [s.p(x, z, front) for x, z in inset2(ring, .045)]
            pts += [s.p(x, z, front - .05) for x, z in ring] + [s.p(x, z, -1) for x, z in ring]
            faces = [(0, 1, 2, 3), (8, 11, 10, 9)]
            for k in range(4):
                q = (k + 1) % 4
                faces += [(k, k + 4, q + 4, q), (k + 4, k + 8, q + 8, q + 4)]
            roof.add(pts, faces, "stone_dark" if key else "stone")
            e0, e1 = arc(i, 1.44, 1.09), arc(i + 1, 1.44, 1.09)
            quad = [e0, e1, (e1[0], zt), (e0[0], zt)]
            roof.add([s.p(x, z, d) for d in (-.07, -2.2) for x, z in quad],
                     [(0, 1, 2, 3), (7, 6, 5, 4)] + [(k, k + 4, (k + 1) % 4 + 4, (k + 1) % 4) for k in range(4)],
                     "stone")
        lun = [arc(i, 1.02, .74) for i in range(n + 1)]
        roof.add([s.p(x, z, d) for d in (-.3, -.5) for x, z in lun],
                 [tuple(range(n + 1)), tuple(reversed(range(n + 1, 2 * n + 2)))]
                 + [(i, i + n + 1, (i + 1) % (n + 1) + n + 1, (i + 1) % (n + 1)) for i in range(n + 1)], "glow")
        s.box(roof, (c - 1.02, c + 1.02), (H - .01, H + .1), (-.12, -.6), "timber_dark", .02)
        for a in (-.5, 0, .5):
            s.box(roof, (c + a - .03, c + a + .03), (H + .05, H + .72 * math.sqrt(1 - a * a) + .02), (-.22, -.32), "metal", 0)
        s.box(roof, (c - 1.62, c + 1.62), (zt - .02, zt + .16), (.1, -2.2), "stone", .05)
        q = [s.p(c + a, 0, d) for a, d in ((-1.58, .06), (1.58, -2.1))]
        snow_cap(roof, min(q[0].x, q[1].x), max(q[0].x, q[1].x), min(q[0].y, q[1].y), max(q[0].y, q[1].y),
                 zt + .15, .17, .08, .12, .95, .5, step=.42)
        for sg in (-1, 1):
            a = c + sg * 1.95
            if abs(a) < s.half - .6:
                lantern(roof, s.p(a, 2.47, .06), s.n)
    # Drum, cornice and dome are 16-sided and stretched to the footprint.
    N = 16

    def el(i, k, z, rx=6.45, ry=7.4):
        t = math.tau * (i + .5) / N
        return V(rx * k * math.cos(t), ry * k * math.sin(t), z)

    zc0, zc1 = 3.42, 3.86
    ring = [el(i, .915, z) for z in (H, zc0 + .02) for i in range(N)]
    roof.add(ring, [(i, (i + 1) % N, N + (i + 1) % N, N + i) for i in range(N)], "stone_dark")
    for i in range(N):
        a, b, c, d = el(i, .915, top0), el(i + 1, .915, top0), el(i + 1, .915, zc0), el(i, .915, zc0)
        nrm = (b - a).cross(d - a).normalized()
        tile(roof, [a, b, c, d], nrm, .08, "stone", apex=.02)
        a, b = i + .008, i + .992
        pts = []
        for z, k in ((zc0, .955), (zc0 + .07, 1), (zc1 - .06, 1), (zc1, .985)):
            for f, q in ((a, k), (b, k), (b, .84), (a, .84)):
                # Chord points, so the cornice stays straight between the 16 corners.
                lo = el(math.floor(f), q, z)
                hi = el(math.floor(f) + 1, q, z)
                pts.append(lo.lerp(hi, f - math.floor(f)))
        faces = [(3, 2, 1, 0), (12, 13, 14, 15)]
        for k in range(3):
            for e in range(4):
                g, h = k * 4 + e, k * 4 + (e + 1) % 4
                faces.append((g, h, h + 4, g + 4))
        roof.add(pts, faces, "stone" if i % 5 else "stone_dark")
    # Dome: a zigzag band of triangles, then ribbed plates, as in the drawing.
    dh, dz = 2.75, zc1 - .02
    rings = [(.885, 0, 0), (.755, .46, .5), (.47, .82, .5), (.15, 1.0, .5)]
    dome = [[el(i + off, k, dz + dh * f) for i in range(N)] for k, f, off in rings]
    center = V(0, 0, dz)
    under = [p + (center - p).normalized() * .04 for row in dome for p in row]
    faces = []
    for k in range(3):
        for i in range(N):
            a, b, c, d = k * N + i, k * N + (i + 1) % N, (k + 1) * N + i, (k + 1) * N + (i + 1) % N
            faces += [(a, b, c), (b, d, c)]
    faces.append(tuple(range(3 * N, 4 * N)))
    roof.add(under, faces, "stone_dark", ref=center)

    def plate(pts, k):
        n = (pts[1] - pts[0]).cross(pts[-1] - pts[0]).normalized()
        if n.dot(pts[0] - center) < 0:
            n = -n
        tile(roof, pts, n, .07 * r(.7, 1.1), "stone" if k % 7 == 3 else "roof", .022, .045)

    for i in range(N):
        a, b, c, d = dome[0][i], dome[0][(i + 1) % N], dome[1][i], dome[1][(i + 1) % N]
        plate([a, b, c], i)
        plate([b, d, c], i + 4)
        for k in (1, 2):
            plate([dome[k][i], dome[k][(i + 1) % N], dome[k + 1][(i + 1) % N], dome[k + 1][i]], i * 3 + k)
    cap = dz + dh
    lathe(roof, V(0, 0, cap), [(1.3, -.12), (1.36, .02), (1.2, .3), (1.05, .36)], "roof", 9)
    lathe(roof, V(0, 0, cap), [(1.12, .33), (1.2, .4), (.98, .52), (.4, .64)], "snow", 9)
    # Snow ring on the cornice, climbing raggedly onto the foot of the dome.
    top, low, outs = [], [], []
    for i in range(2 * N):
        def e(k, z, i=i):
            p = el(i / 2, k, z) if i % 2 == 0 else el(i // 2, k, z).lerp(el(i // 2 + 1, k, z), .5)
            return p
        climb = r(.02, .14) if i % 2 else r(.1, .3)
        top.append([e(1.0, zc1 + .19), e(.955, zc1 + r(.24, .36)), e(.9, zc1 + r(.26, .4)),
                    e(.885 - .13 * climb / .46, zc1 + dh * climb + .13), e(.8, zc1 + dh * climb - .15)])
        low.append([e(k, zc1 - .05) for k in (.985, .955, .9, .86, .8)])
        outs.append(e(1, 0).normalized())
    sheet(roof, top, low, "snow", wrap=True)
    lip(roof, [row[0] for row in top], outs, .2, True, drop=.24, drip=.42, icicles=.4, step=.46)
    # Patches still clinging to the dome.

    def dome_at(ang, f):
        k = f * 2 if f < 1 else 2 - 1e-6
        j = int(k)
        i = ang % N
        i0 = int(i)
        a = dome[1 + j][i0].lerp(dome[1 + j][(i0 + 1) % N], i - i0)
        b = dome[2 + j][i0].lerp(dome[2 + j][(i0 + 1) % N], i - i0)
        p = a.lerp(b, k - j)
        return p, (p - center).normalized()

    for ang, f, size in ((9.6, .62, .75), (13.6, .55, .85), (3.2, .5, .9), (6.4, .7, .6),
                         (11.9, .16, .6), (15.2, .2, .7), (1.3, .72, .6), (7.7, .12, .8)):
        k = 9
        rim = []
        for i in range(k):
            t = math.tau * i / k
            q = size * r(.6, 1.15)
            p, n = dome_at(ang + q * math.cos(t), min(.98, max(.01, f + .32 * q * math.sin(t))))
            rim.append((p, n))
        p, n = dome_at(ang, f)
        verts = [a - b * .06 for a, b in rim] + [a.lerp(p, .22) + b * .14 for a, b in rim] + [p + n * .24]
        roof.add(verts, [(i, (i + 1) % k, k + (i + 1) % k, k + i) for i in range(k)]
                 + [(k + i, k + (i + 1) % k, 2 * k) for i in range(k)], "snow", ref=p - n * .3)


def inset2(quad, k):
    pts = [V(x, z, 0) for x, z in quad]
    n = (pts[1] - pts[0]).cross(pts[2] - pts[0]).normalized()
    return [(p.x, p.y) for p in inset(pts, n, k)]


def sprig(m, s, a, z, count, d=-0.085, tall=0.5):
    """A creeping plant: a thin stem with chunky leaves, kept inside the footprint."""
    p = s.p(a, z, d)
    for i in range(count):
        q = p + s.u * r(-.07, .07) + Z * tall / count
        beam(m, p, q, .02, .02, "leaf", 0)
        for sg in (-1, 1):
            tip = q + s.u * sg * r(.1, .17) + Z * r(-.03, .09) + s.n * .04
            mid = q.lerp(tip, .5)
            m.add([q, mid + Z * .05, tip, mid - Z * .05, mid + s.n * .04],
                  [(0, 1, 4), (1, 2, 4), (2, 3, 4), (3, 0, 4), (3, 2, 1, 0)], "leaf")
        p = q


def grass(m, s, a, z=0.0, d=-0.05):
    for i in range(5):
        x = a + (i - 2) * .035
        tip = s.p(x + (i - 2) * .05, z + r(.2, .38), d)
        m.add([s.p(x - .018, z, d), s.p(x + .018, z, d), s.p(x, z, d - .025), tip],
              [(0, 1, 3), (1, 2, 3), (2, 0, 3), (0, 2, 1)], "leaf")


def tas_duvar(m, _):
    W, D, cap = 4, 1, 2.08
    box(m, (-W / 2 + .1, -D / 2 + CORE, 0), (W / 2 - .1, D / 2 - CORE, cap + .05), "stone_dark", 0)
    for sx in (-1, 1):             # closes the seams between the end blocks
        box(m, (sx * (W / 2 - .08), -D / 2 + .08, 0), (sx * (W / 2 - .4), D / 2 - .08, H - .1), "stone_dark", 0)
    for sx in (-1, 1):
        z = 0
        for i, h in enumerate((.58, .46, .54, .5)):
            w = .72 if (i + (sx > 0)) % 2 else .46
            box(m, (sx * W / 2, -D / 2, z), (sx * (W / 2 - w), D / 2, z + h - .015),
                "stone_dark" if (i + sx) % 4 == 0 else "stone", .055, .02)
            z += h
    for name, ledge in (("S", (.1, 1.27)), ("N", (-1.52, -.35))):
        s = Side(name, W, D)
        stones(m, rect(-W / 2 + .45, W / 2 - .45, 0, cap), s.on(-CORE), s.n, .52)
        # A stepped lower course carrying its own snow, like the drawing's right side.
        a0, a1 = ledge
        for i in range(2):
            x0, x1 = a0 + (a1 - a0) * i / 2, a0 + (a1 - a0) * (i + 1) / 2
            s.box(m, (x0, x1 - .02), (0, .74 + r(-.05, .05)), (0, -.3), "stone", .055, .02)
        drift(m, s, a0 + .03, a1 - .03, .7, .2)
        drift(m, s, -1.5 if name == "S" else -.3, .1 if name == "S" else 1.5, 0, .24)
        sprig(m, s, -.75 if name == "S" else .5, .95, 4)
        sprig(m, s, 1.0 if name == "S" else -1.0, .8, 6, tall=.95)
        grass(m, s, -.35 if name == "S" else .9)
        grass(m, s, -1.2 if name == "S" else 1.3)
    x = -W / 2
    for w in (.86, .7, .92, .74, .78):
        h = H - r(0, .05)
        box(m, (x, -D / 2, cap), (x + w - .02, D / 2, h), "stone", .055, .02)
        snow_cap(m, x + .05, x + w - .07, -D / 2 + .05, D / 2 - .05, h - .01, .17, .13, .12, .4)
        x += w


def tas_duvar_kose(m, _):
    z = 0
    for i, h in enumerate((.6, .5, .54, .44, .42)):
        k = 0 if i in (0, 4) else (.03, .0, .045)[i % 3]
        t = z + h - (.015 if i < 4 else 0)
        if i in (1, 3):            # two stones side by side, turned every other course
            for sg in (-1, 1):
                lo, hi = (sg * .008, -.5 + k), (sg * (.5 - k), .5 - k)
                if i == 3:
                    lo, hi = lo[::-1], hi[::-1]
                box(m, (*lo, z), (*hi, t), "stone" if sg > 0 else "stone_dark", .055, .015)
        else:
            box(m, (-.5 + k, -.5 + k, z), (.5 - k, .5 - k, t), "stone", .06, .02)
        z += h
    box(m, (-.42, -.42, 0), (.42, .42, 2.4), "stone_dark", 0)
    snow_cap(m, -.44, .44, -.44, .44, H - .01, .22, .15, .16, .3)
    for name in "NESW":
        drift(m, Side(name, 1, 1), -.4, .4, .58, .13, .05)


def ahsap_duvar(m, _):
    W, D, foot = 4, 1, .36
    x = -W / 2
    for w in (.75, .9, .6, .95, .8):
        for y0, y1 in ((-.5, r(-.08, .08)), (None, .5)):
            y0 = split + .015 if y0 is None else y0
            split = y1
            box(m, (x, y0, 0), (x + w - .015, y1, foot - r(0, .06)), "stone" if rnd.random() < .7 else "stone_dark", .05, .03)
        x += w
    box(m, (-W / 2 + .05, -.42, 0), (W / 2 - .05, .42, foot - .08), "stone_dark", 0)
    box(m, (-W / 2 + .05, -.13, .2), (W / 2 - .05, .13, 2.1), "timber_dark", 0)
    for name in "SN":
        s = Side(name, W, D)
        planks(m, rect(-1.55, 1.55, foot, 2.0), s.on(-.37), s.n, .34, .06)
        for z0, z1 in ((.42, .66), (1.9, 2.16)):
            s.box(m, (-1.6, 1.6), (z0, z1), (-.2, -.4), "timber", .035)
        for k, (a, b) in enumerate(((-1.45, -.45), (.05, -.45), (.2, .85), (1.5, .85))):
            up = (a, .62), (b, 1.94)
            beam(m, s.p(*up[0], -.265 - k % 2 * .012), s.p(*up[1], -.265 - k % 2 * .012), .1, .2, "timber", .025, up=s.n.cross(Z) + Z * .01)
        # Snow lying on the footing against the panel.
        n = 9
        top, low = [], []
        for i in range(n + 1):
            a = -1.62 + 3.24 * i / n
            top.append([s.p(a, foot + r(.0, .05), -.05 - r(0, .1)), s.p(a, foot + r(.08, .14), -.2),
                        s.p(a, foot + r(.12, .3), -.34)])
            low.append([s.p(a, foot - .12, -.07 - .06), s.p(a, foot - .12, -.2), s.p(a, foot - .12, -.34)])
        sheet(m, top, low, "snow")
    snow_cap(m, -1.5, 1.5, -.24, .24, 2.15, .09, .08, .08, .4)
    for sx in (-1, 1):
        c = sx * 1.72
        box(m, (c - .28, -.3, .1), (c + .28, .3, 2.3), "timber", .045, .012)
        for name in "SN":
            s = Side(name, W, D)
            s.box(m, (c - .275, c + .275), (foot - .05, foot + .1), (-.12, -.3), "snow", .05, .03)
        # Pointed snow hat, the drawing's signature.
        h = [V(c + x, y, z) for x, y, z in ((-.29, -.31, 2.27), (.29, -.31, 2.27), (.29, .31, 2.27), (-.29, .31, 2.27),
                                            (-.27, -.29, 2.36), (.27, -.29, 2.38), (.27, .29, 2.36), (-.27, .29, 2.39),
                                            (.03, -.02, 2.56))]
        m.add(h, [(3, 2, 1, 0)] + [(i, (i + 1) % 4, 4 + (i + 1) % 4, 4 + i) for i in range(4)]
              + [(4 + i, 4 + (i + 1) % 4, 8) for i in range(4)], "snow")


def kapi_kemeri(m, roof):
    for sx in (-1, 1):
        c = sx * 2.5

        def pier(z0, z1, w0, d0, w1, d1):
            """Tapered pier section: dark core with separate stones on its four faces."""
            lo = [V(c + x * w0 / 2, y * d0 / 2, z0) for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            hi = [V(c + x * w1 / 2, y * d1 / 2, z1) for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            inner = [p - V((p.x - c) * .12, p.y * .07, 0) for p in lo + hi]
            m.add(inner, [(3, 2, 1, 0), (4, 5, 6, 7)] + [(i, (i + 1) % 4, 4 + (i + 1) % 4, 4 + i) for i in range(4)],
                  "stone_dark")
            for i in range(4):
                a, b, e, f = inner[i], inner[(i + 1) % 4], inner[4 + (i + 1) % 4], inner[4 + i]
                n = (b - a).cross(f - a).normalized()
                wide = (b - a).length
                stones(m, rect(0, 1 * wide, 0, z1 - z0),
                       lambda u, v: a.lerp(b, u / wide).lerp(f.lerp(e, u / wide), v / (z1 - z0)), n, .5, .05, .012)

        y = -1.0
        for i, d in enumerate((.72, .6, .68)):
            box(m, (c - .5, y, 0), (c + .5, y + d - .015, .46 - .06 * (i == 1)), "stone" if i != 1 else "stone_dark", .07, .03)
            y += d
        pier(.4, 1.5, .9, 1.8, .8, 1.62)
        box(m, (c - .47, -.93, 1.48), (c + .47, .02, 1.9), "stone", .06, .02)
        box(m, (c - .47, .035, 1.48), (c + .47, .93, 1.9), "stone", .06, .02)
        pier(1.88, 2.9, .82, 1.64, .7, 1.45)
        for z, w, d, over, h in ((.43, .49, .98, .1, .18), (1.88, .46, .92, .11, .13)):
            for sg, axis in ((-1, 0), (1, 0), (-1, 1), (1, 1)):   # snow on both ledges
                n = V(sg, 0, 0) if axis == 0 else V(0, sg, 0)
                u = V(0, 1, 0) if axis == 0 else V(1, 0, 0)
                reach, half = (w, d) if axis == 0 else (d, w)
                k = 5 if axis == 0 else 3
                top, low = [], []
                for i in range(k + 1):
                    p = V(c, 0, 0) + u * (half - .03) * (2 * i / k - 1)
                    rise = h * (.45 if i in (0, k) else r(.7, 1.3))
                    top.append([p + n * reach + Z * (z + r(-.05, .02)), p + n * (reach - .05) + Z * (z + r(.04, .08)),
                                p + n * (reach - over - .09) + Z * (z + rise)])
                    low.append([p + n * (reach - .04) + Z * (z - .1), p + n * (reach - .08) + Z * (z - .1),
                                p + n * (reach - over - .09) + Z * (z - .1)])
                sheet(m, top, low, "snow")
        for y in (-.62, .62):      # knee braces start above the 2.3 m clearance
            beam(roof, V(sx * 2.15, y, 2.36), V(sx * 1.2, y, 3.06), .2, .24)
        beam(roof, V(sx * 2.62, -1.12, 3.0), V(sx * 2.62, 1.12, 3.0), .36, .32, "timber_dark")

    def T(s, t, z):
        return V(s, t, z)

    S, tan, zr = 3.55, .5, 4.98
    gable(roof, T, S, -1.4, 1.4, zr, tan, .32, cell=.95)
    for sg in (-1, 1):
        beam(roof, V(-3.05, sg * .72, 3.12), V(3.05, sg * .72, 3.12), .3, .34)
        beam(roof, V(0, sg * .72, 3.2), V(0, sg * .72, zr - .2), .28, .24)
        for s in (-1, 1):
            beam(roof, V(s * .15, sg * .72, 3.35), V(s * 1.35, sg * .72, zr - .3 - tan * 1.35), .18, .2)
            beam(roof, V(-s * .05, sg * 1.28, zr - .3), V(s * (S + .03), sg * 1.28, zr - .3 - tan * S), .2, .34, bev=.04)
    for a in (-2.75, 0, 2.75):
        z = zr - .36 - tan * abs(a)
        beam(roof, V(a, -1.5, z), V(a, 1.5, z), .34, .32, "timber_dark" if a else "timber")


# ---------------------------------------------------------------- checks, export, preview

DOORS = {
    "hamam": {"N": [10], "E": [5], "S": [9], "W": [8]},
    "kaplica_evi": {"N": [9], "S": [7]},
    "cay_evi": {"W": [3], "E": [5]},
    "tas_kulube": {"N": [4], "S": [4]},
}
PARTS = {
    "hamam": (hamam, 14, 16), "kaplica_evi": (kaplica_evi, 12, 8), "cay_evi": (cay_evi, 9, 10),
    "tas_kulube": (tas_kulube, 10, 9), "tas_duvar": (tas_duvar, 4, 1),
    "tas_duvar_kose": (tas_duvar_kose, 1, 1), "ahsap_duvar": (ahsap_duvar, 4, 1),
    "kapi_kemeri": (kapi_kemeri, 6, 2),
}


def material(name):
    rgb = [int(COLORS[name][i:i + 2], 16) / 255 for i in (1, 3, 5)]
    rgb = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in rgb]
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*rgb, 1)
    mat.use_nodes = True
    shader = mat.node_tree.nodes["Principled BSDF"]
    shader.inputs["Base Color"].default_value = (*rgb, 1)
    shader.inputs["Roughness"].default_value = 0.85
    if name == "glow":
        shader.inputs["Emission Color"].default_value = (*rgb, 1)
        shader.inputs["Emission Strength"].default_value = 2.5
    return mat


def to_object(data, name, mats):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(data.v, [], data.f)
    used = sorted(set(data.m))
    for i in used:
        mesh.materials.append(mats[NAMES[i]])
    uv = mesh.uv_layers.new(name="UVMap")
    for poly, mat in zip(mesh.polygons, data.m):
        poly.material_index = used.index(mat)
        n = poly.normal
        axis = max(range(3), key=lambda k: abs(n[k]))
        for loop in poly.loop_indices:          # box projection, 1 UV unit = 1 m
            p = mesh.vertices[mesh.loops[loop].vertex_index].co
            uv.data[loop].uv = ((p.y, p.z), (p.x, p.z), (p.x, p.y))[axis]
    mesh.validate()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def triangles(data):
    return sum(len(f) - 2 for f in data.f)


def check(key, W, D, walls, roof):
    for data in (walls, roof):
        for p in data.v:
            assert p.z > -1e-4, f"{key}: below ground {p}"
            if p.z < 2.2:
                assert abs(p.x) <= W / 2 + 1e-4 and abs(p.y) <= D / 2 + 1e-4, f"{key}: outside footprint {p}"
    tree = BVHTree.FromPolygons(walls.v + roof.v, walls.f + [tuple(i + len(walls.v) for i in f) for f in roof.f])

    def clear(lo, hi, what):
        points = [V(*(hi[k] if (i >> k) & 1 else lo[k] for k in range(3))) for i in range(8)]
        assert not tree.overlap(BVHTree.FromPolygons(points, PLAIN)), f"{key}: {what} blocked"
        inside = [p for p in walls.v + roof.v if all(lo[k] < p[k] < hi[k] for k in range(3))]
        assert not inside, f"{key}: {what} blocked at {inside[0]}"

    if key == "kapi_kemeri":
        clear((-1.999, -1.6, .01), (1.999, 1.6, 2.3 - 1e-3), "passage")
    doors = 0
    for name in "NESW":
        s = Side(name, W, D)
        gaps = [s.door(o) for o in DOORS.get(key, {}).get(name, ())]
        doors += len(gaps)
        for g in gaps:
            a, b = s.p(g + .001, .025, .5), s.p(g + 1.999, 2.299, -1.3)
            clear([min(q) for q in zip(a, b)], [max(q) for q in zip(a, b)], f"door {name}")
        # The gate is open and the fence panel is thinner than its footing seen end-on.
        if key == "kapi_kemeri" or key == "ahsap_duvar" and name in "EW":
            continue
        # Everywhere else a ray from outside must hit the wall within its thickness.
        tall = 2.2
        a = -s.half + .1
        while a < s.half - .09:
            if not any(g - .02 < a < g + 2.02 for g in gaps):
                z = .05
                while z < tall:
                    depth = 1.0
                    hit = tree.ray_cast(s.p(a, z, .5), -s.n, .5 + depth)
                    assert hit[0], f"{key}: hole in {name} wall at a={a:.2f} z={z:.2f}"
                    z += .215
            a += .117
    if key in DOORS:
        x, y = W / 2 - 1.001, D / 2 - 1.001
        clear((-x, -y, .025), (x, y, 2.45), "interior")
    pts = [p for p in walls.v if p.z < 2.2]
    size = [max(p[k] for p in pts) - min(p[k] for p in pts) for k in range(3)]
    count = triangles(walls), triangles(roof)
    assert sum(count) < (15000 if key in DOORS else 6000), f"{key}: {count} triangles"
    print(f"{key}: {sum(count)} tris (walls {count[0]}, roof {count[1]}), base {size[0]:.2f} x {size[1]:.2f} m, "
          f"top {max(p.z for p in walls.v + roof.v):.2f} m, {doors} doors clear", flush=True)


def export(key, obj, roof):
    # The child must be called exactly "roof" in every file, so it borrows the name for the export.
    names = obj.name, roof and roof.name
    obj.name = key
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    if roof:
        roof.name = "roof"
        assert roof.name == "roof"
        roof.select_set(True)
    bpy.context.view_layer.objects.active = obj
    result = bpy.ops.export_scene.fbx(
        filepath=str(OUTPUT / f"{key}.fbx"), use_selection=True,
        object_types={"MESH"}, axis_forward="-Z", axis_up="Y",
        bake_space_transform=True, global_scale=1.0, apply_scale_options="FBX_SCALE_UNITS",
        add_leaf_bones=False, bake_anim=False,
    )
    assert result == {"FINISHED"}, key
    if roof:
        roof.name = names[1]


def preview(models, big):
    scene = bpy.context.scene
    world = bpy.data.worlds.new("Studio")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (.62, .72, .9, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = .42
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
    sun.data.energy, sun.data.angle, sun.data.color = 2.1, .05, (1, .93, .84)
    sun.rotation_euler = (math.radians(48), 0, math.radians(-38))
    scene.collection.objects.link(sun)
    bpy.ops.mesh.primitive_plane_add(size=300)
    ground = bpy.context.object
    mat = bpy.data.materials.new("ground")
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (.42, .45, .5, 1)
    ground.data.materials.append(mat)
    man = bpy.data.objects.new("man", bpy.data.meshes.new("man"))   # 1.75 m scale figure
    body = Mesh()
    lathe(body, V(0, 0, 0), [(.16, 0), (.27, .9), (.24, 1.4), (.1, 1.45), (.14, 1.55), (.13, 1.7), (.05, 1.75)], "cloth", 8)
    man.data.from_pydata(body.v, [], body.f)
    scene.collection.objects.link(man)
    camera = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    camera.data.type = "ORTHO"
    camera.data.clip_end = 500
    scene.collection.objects.link(camera)
    scene.camera = camera
    text = bpy.data.objects.new("label", bpy.data.curves.new("label", "FONT"))
    text.data.align_x = "CENTER"
    text.parent = camera
    ink = bpy.data.materials.new("ink")
    ink.use_nodes = True
    ink.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (.01, .01, .02, 1)
    text.data.materials.append(ink)
    scene.collection.objects.link(text)
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True
    scene.view_settings.view_transform = "Standard"
    px = 1000 if big else 640
    scene.render.resolution_x = scene.render.resolution_y = px
    shots = [(k, True) for k in models if k in DOORS] + [(k, False) for k in models if k in DOORS]
    shots += [(k, True) for k in models if k not in DOORS]
    cols = 2 if big else 4
    rows = math.ceil(len(shots) / cols)
    page = np.ones((rows * px, cols * px, 4), np.float32)
    temp = Path(tempfile.mkdtemp()) / "tile.png"
    for i, (key, roofed) in enumerate(shots):
        for k, (obj, roof) in models.items():
            obj.hide_render = k != key
            if roof:
                roof.hide_render = k != key or not roofed
        _, W, D = PARTS[key]
        size = {"hamam": 21.5, "kaplica_evi": 16.5, "cay_evi": 15.5, "tas_kulube": 15.5, "kapi_kemeri": 9.5}.get(key, 5.6)
        focus = V(0, 0, {"hamam": 2.4, "kaplica_evi": 2.6, "kapi_kemeri": 2.0}.get(key, 1.7 if size > 6 else 1.2))
        away = V(-.62, -1, (.45 if big else .95) if roofed else 1.5).normalized() if key in DOORS else V(-.5, -1, .62).normalized()
        camera.location = focus + away * 80
        camera.rotation_euler = (-away).to_track_quat("-Z", "Y").to_euler()
        camera.data.ortho_scale = size
        man.location = V(-W / 2 - .7, -D / 2 - .5, 0)
        text.data.body = key + ("" if roofed else " (roof hidden)")
        text.data.size = size * .045
        text.location = (0, -size * .485, -5)
        man.hide_render = not roofed
        scene.render.filepath = str(temp)
        bpy.ops.render.render(write_still=True)
        image = bpy.data.images.load(str(temp))
        buffer = np.empty(px * px * 4, np.float32)
        image.pixels.foreach_get(buffer)
        bpy.data.images.remove(image)
        x, y = i % cols * px, (rows - 1 - i // cols) * px
        page[y:y + px, x:x + px] = buffer.reshape(px, px, 4)
    out = bpy.data.images.new("page", cols * px, rows * px)
    out.pixels.foreach_set(page.ravel())
    out.filepath_raw = str(PREVIEW if not big else Path(tempfile.gettempdir()) / "kaplica_look.png")
    out.file_format = "PNG"
    out.save()
    print("preview", out.filepath_raw, flush=True)


def main():
    only = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1
    mats = {name: material(name) for name in COLORS}
    models = {}
    for key, (build, W, D) in PARTS.items():
        if only and key not in only:
            continue
        rnd.seed(key)
        walls, roof = Mesh(), Mesh()
        build(walls, roof)
        try:
            check(key, W, D, walls, roof)
        except AssertionError as error:      # a quick look still shows the broken part
            if not only:
                raise
            print("FAILED", error, flush=True)
        obj = to_object(walls, key, mats)
        lid = to_object(roof, f"roof_{key}", mats) if roof.f else None
        if lid:
            lid.parent = obj
        models[key] = obj, lid
    if not only:
        OUTPUT.mkdir(parents=True, exist_ok=True)
        for key, (obj, lid) in models.items():
            export(key, obj, lid)
    preview(models, bool(only))


if __name__ == "__main__":
    main()
