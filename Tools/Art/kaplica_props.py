"""Build the Kaplica (hot spring) prop FBXs and a concept/model preview sheet.

blender -b --factory-startup -P Tools/Art/kaplica_props.py [-- key ...]
Naming keys rebuilds only those and skips the sheet unless --sheet is also given.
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
THEME = ROOT / ".claude" / "themes" / "kaplica"

COLORS = {
    "stone": "#6f6a72", "stone_dark": "#4b4752", "timber": "#7a5541", "timber_dark": "#52382c",
    "roof": "#8a7f86", "snow": "#e8edf7", "ice": "#b9dcef", "water": "#5fc4c0", "cloth": "#cfc4ae",
    "towel": "#e4e2e6", "glow": "#ffc46b", "leaf": "#5d7049", "metal": "#8d8f99",
}
MATS = list(COLORS)


def material(name):
    found = bpy.data.materials.get(name)
    if found:
        return found
    result = bpy.data.materials.new(name)
    result.use_nodes = True
    srgb = [int(COLORS[name][i:i + 2], 16) / 255 for i in (1, 3, 5)]
    color = (*(c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in srgb), 1)
    result.diffuse_color = color
    shader = result.node_tree.nodes["Principled BSDF"]
    shader.inputs["Base Color"].default_value = color
    shader.inputs["Roughness"].default_value = 0.25 if name in ("water", "ice") else 0.85
    if name == "glow":
        shader.inputs["Emission Color"].default_value = color
        shader.inputs["Emission Strength"].default_value = 1.0
    return result


class Part:
    """One mesh object assembled from closed, faceted pieces."""

    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.r = random.Random(name)

    def j(self, amount):
        return self.r.uniform(-amount, amount)

    # --- pieces -----------------------------------------------------------
    def add(self, verts, faces, mat, bevel=0.0):
        piece = bmesh.new()
        made = [piece.verts.new(v) for v in verts]
        for face in faces:
            piece.faces.new([made[i] for i in face])
        if bevel:
            bmesh.ops.bevel(piece, geom=list(piece.edges), offset=bevel, segments=1,
                            affect="EDGES", clamp_overlap=True)
        self.merge(piece, mat)

    def merge(self, piece, mat):
        bmesh.ops.recalc_face_normals(piece, faces=list(piece.faces))
        index = {v: self.bm.verts.new(v.co) for v in piece.verts}
        for face in piece.faces:
            self.bm.faces.new([index[v] for v in face.verts]).material_index = MATS.index(mat)
        piece.free()

    def hull(self, points, mat, bevel=0.0):
        piece = bmesh.new()
        verts = [piece.verts.new(p) for p in points]
        bmesh.ops.convex_hull(piece, input=verts)
        bmesh.ops.delete(piece, geom=[v for v in piece.verts if not v.link_faces], context="VERTS")
        if bevel:
            bmesh.ops.dissolve_limit(piece, angle_limit=0.02, verts=list(piece.verts),
                                     edges=list(piece.edges))
            bmesh.ops.bevel(piece, geom=list(piece.edges), offset=bevel, segments=1,
                            affect="EDGES", clamp_overlap=True)
        self.merge(piece, mat)

    def hexa(self, corners, mat, bevel=0.03):
        """corners: four bottom then four top, both in the same winding."""
        self.add(corners, [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5),
                           (2, 3, 7, 6), (3, 0, 4, 7)], mat, bevel)

    def box(self, x, y, z, mat, bevel=0.03, jit=0.012, taper=(1, 1), shift=(0, 0), f=None):
        """Block between the (min, max) pairs. taper scales and shift moves its top."""
        cx, cy = sum(x) / 2, sum(y) / 2
        corners = []
        for zz, sx, sy, dx, dy in ((z[0], 1, 1, 0, 0), (z[1], *taper, *shift)):
            for px, py in ((x[0], y[0]), (x[1], y[0]), (x[1], y[1]), (x[0], y[1])):
                p = Vector((cx + (px - cx) * sx + dx + self.j(jit),
                            cy + (py - cy) * sy + dy + self.j(jit),
                            zz + (self.j(jit) if zz > 0 else 0)))
                corners.append(f(*p) if f else p)
        self.hexa(corners, mat, bevel)

    def sweep(self, points, w, h, mat, bevel=0.012, jit=0.004, up=(0, 0, 1)):
        """Rectangular beam along a path."""
        points = [Vector(p) for p in points]
        verts = []
        for i, p in enumerate(points):
            along = (points[min(i + 1, len(points) - 1)] - points[max(i - 1, 0)]).normalized()
            side = along.cross(Vector(up))
            side = (side if side.length > 0.01 else Vector((1, 0, 0))).normalized()
            top = side.cross(along)
            for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                verts.append(p + side * (a * w / 2 + self.j(jit)) + top * (b * h / 2 + self.j(jit)))
        faces = [(0, 1, 2, 3), tuple(range(len(verts) - 4, len(verts)))]
        for i in range(0, len(verts) - 4, 4):
            faces += [(i + a, i + (a + 1) % 4, i + 4 + (a + 1) % 4, i + 4 + a) for a in range(4)]
        self.add(verts, faces, mat, bevel if len(points) == 2 else 0)

    def lathe(self, profile, n, mat, m=Matrix()):
        """Closed (r, z) profile spun about the local Z axis of m."""
        verts = [m @ Vector((r * math.cos(math.tau * i / n), r * math.sin(math.tau * i / n), z))
                 for i in range(n) for r, z in profile]
        k = len(profile)
        self.add(verts, [(i * k + a, i * k + (a + 1) % k, (i + 1) % n * k + (a + 1) % k,
                          (i + 1) % n * k + a) for i in range(n) for a in range(k)], mat)

    def cone(self, p0, p1, r0, r1, n, mat):
        p0, p1 = Vector(p0), Vector(p1)
        q = (p1 - p0).to_track_quat("Z", "Y")
        ring = [Vector((math.cos(math.tau * i / n), math.sin(math.tau * i / n), 0)) for i in range(n)]
        self.hull([p0 + q @ (v * r0) for v in ring] + [p1 + q @ (v * r1) for v in ring], mat)

    def rock(self, c, rx, ry, h, mat, n=7, levels=((0, 1), (0.38, 0.93), (0.75, 0.62), (1, 0.24))):
        points = []
        spin = self.r.random() * math.tau
        for t, k in levels:
            for i in range(n):
                a = spin + math.tau * (i + 0.5 * (t > 0.3) + self.j(0.22)) / n
                s = k * self.r.uniform(0.86, 1.08)
                points.append(Vector(c) + Vector((rx * s * math.cos(a), ry * s * math.sin(a),
                                                  h * (t + (self.j(0.07) if 0 < t < 1 else 0)))))
        self.hull(points, mat)

    def stones(self, f, length, height, nu, nz, mats=("stone",), depth=0.05, gap=0.014):
        """Irregular fitted stones on the face f(u, z, out)."""
        seeds = [((i + 0.5 * (k % 2) + 0.25 + self.j(0.27)) * length / nu,
                  (k + 0.5 + self.j(0.24)) * height / nz)
                 for k in range(nz) for i in range(-1, nu + 1)]
        for sx, sz in seeds:
            cell = [(0, 0), (length, 0), (length, height), (0, height)]
            for ox, oz in seeds:
                if (ox, oz) == (sx, sz):
                    continue
                nx, nz_ = ox - sx, oz - sz
                size = math.hypot(nx, nz_)
                limit = (nx * (ox + sx) + nz_ * (oz + sz)) / 2 - gap * size
                clipped = []
                for a, b in zip(cell, cell[1:] + cell[:1]):
                    da, db = nx * a[0] + nz_ * a[1] - limit, nx * b[0] + nz_ * b[1] - limit
                    if da <= 0:
                        clipped.append(a)
                    if da * db < 0:
                        t = da / (da - db)
                        clipped.append((a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t))
                cell = clipped
                if len(cell) < 3:
                    break
            if len(cell) < 3:
                continue
            cu, cz = (sum(p[i] for p in cell) / len(cell) for i in (0, 1))
            reach = min(math.hypot(u - cu, z - cz) for u, z in cell)
            if reach < 0.03:
                continue
            k, n = 1 - min(0.03 / reach, 0.4), len(cell)
            out = depth * self.r.uniform(0.75, 1.0)
            verts = [f(u, z, -0.03) for u, z in cell] + [f(u, z, out * 0.6) for u, z in cell]
            verts += [f(cu + (u - cu) * k, cz + (z - cz) * k, out) for u, z in cell]
            verts.append(f(cu + self.j(reach * 0.4), cz + self.j(reach * 0.4), out * 1.25))
            faces = [tuple(range(n))]
            for i in range(n):
                b = (i + 1) % n
                faces += [(i, b, n + b, n + i), (n + i, n + b, 2 * n + b, 2 * n + i),
                          (2 * n + i, 2 * n + b, 3 * n)]
            self.add(verts, faces, self.r.choice(mats))

    # --- snow -------------------------------------------------------------
    def snow(self, f, u, v, h, step=0.17, lip=0.035, drip=0.13, ragged=0.0, mat="snow"):
        """Thick faceted slab on the surface f(u, v, height) with a dripping lip."""
        nu, nv = (max(2, round((b - a) / step)) for a, b in (u, v))
        verts, edge = [], {}
        for i in range(nu + 1):
            for k in range(nv + 1):
                du = (i == nu) - (i == 0)
                dv = (k == nv) - (k == 0)
                inside = not (du or dv)
                pu = u[0] + (u[1] - u[0]) * i / nu + (self.j(step * 0.25) if not du else 0)
                pv = v[0] + (v[1] - v[0]) * k / nv + (self.j(step * 0.25) if not dv else 0)
                pull = self.r.random() * ragged + (0.03 if du and dv else 0)
                pu, pv = pu - du * pull, pv - dv * pull
                verts.append(f(pu, pv, h * (self.r.uniform(0.55, 1.0) if inside
                                            else self.r.uniform(0.42, 0.6))))
                if not inside:
                    edge[i, k] = (len(verts) - 1, pu, pv, du, dv, pull)
        faces = []
        for i in range(nu):
            for k in range(nv):
                a, b = i * (nv + 1) + k, (i + 1) * (nv + 1) + k
                faces += ([(a, b, b + 1), (a, b + 1, a + 1)] if self.r.random() < 0.5
                          else [(a, b, a + 1), (b, b + 1, a + 1)])
        loop = ([(i, 0) for i in range(nu)] + [(nu, k) for k in range(nv)]
                + [(i, nv) for i in range(nu, 0, -1)] + [(0, k) for k in range(nv, 0, -1)])
        n, start = len(loop), len(verts)
        for row in (0, 1):
            for at, key in enumerate(loop):
                _, pu, pv, du, dv, pull = edge[key]
                if row == 0:
                    drop = drip * (self.r.uniform(0.55, 1.0) if at % 2 else self.r.uniform(0.12, 0.35))
                    if pull > lip - 0.005:  # too far in to hang: a drip would resurface under the slab
                        drop = 0.015
                    verts.append(f(pu + du * lip, pv + dv * lip, -drop))
                else:
                    verts.append(f(pu - du * 0.04, pv - dv * 0.04, -0.012))
        for i in range(n):
            b = (i + 1) % n
            top, nxt = edge[loop[i]][0], edge[loop[b]][0]
            faces += [(top, nxt, start + b, start + i), (start + i, start + b, start + n + b, start + n + i)]
        faces.append(tuple(range(start + n, start + 2 * n)))
        self.add(verts, faces, mat)

    def mound(self, f, cu, cv, ru, rv, h, n=9):
        """Low snow pile sitting on f(u, v, height)."""
        verts = []
        for k, z in ((1.0, -0.012), (0.9, 0.42), (0.5, 0.86)):
            for i in range(n):
                a = math.tau * (i + self.j(0.2)) / n
                s = k * self.r.uniform(0.82, 1.08)
                verts.append(f(cu + ru * s * math.cos(a), cv + rv * s * math.sin(a),
                               h * z * self.r.uniform(0.85, 1.1) if z > 0 else z))
        verts.append(f(cu + self.j(ru * 0.15), cv + self.j(rv * 0.15), h))
        faces = [tuple(range(n))]
        for i in range(n):
            b = (i + 1) % n
            faces += [(i, b, n + b, n + i), (n + i, n + b, 2 * n + b, 2 * n + i),
                      (2 * n + i, 2 * n + b, 3 * n)]
        self.add(verts, faces, "snow")

    def drape(self, cap_of, cx, cy, drop, n=12, thick=0.06, peak=0.12):
        """Snow cap that follows the already built mesh, found by casting rays at its axis."""
        tree = BVHTree.FromBMesh(cap_of)
        top = max(v.co.z for v in cap_of.verts)
        rows = []
        drops = [drop * (self.r.uniform(0.8, 1.25) if i % 3 == 1 else self.r.uniform(0.4, 0.75))
                 for i in range(n)]
        for t, out in ((1.0, -0.03), (1.0, thick * 0.75), (0.45, thick * 1.2), (0, thick * 0.5)):
            row = []
            for i in range(n):
                a = math.tau * i / n
                way = Vector((math.cos(a), math.sin(a), 0))
                z = top - max(drops[i] * t, 0.02)
                hit = tree.ray_cast(Vector((cx, cy, z)) + way * 3, -way, 3)[0]
                reach = (hit - Vector((cx, cy, z))).length if hit else 0.05
                row.append(Vector((cx, cy, z)) + way * (reach + out) + Vector((0, 0, 0 if t else 0.02 + thick * self.r.uniform(0.7, 1.2))))
            rows.append(row)
        verts = [p for row in rows for p in row] + [Vector((cx, cy, top + peak))]
        faces = [tuple(range(n))]
        for r in range(3):
            faces += [(r * n + i, r * n + (i + 1) % n, (r + 1) * n + (i + 1) % n, (r + 1) * n + i)
                      for i in range(n)]
        faces += [(3 * n + i, 3 * n + (i + 1) % n, 4 * n) for i in range(n)]
        self.add(verts, faces, "snow")

    def icicle(self, p, length, r=0.022):
        self.cone(p, Vector(p) - Vector((0, 0, length)), r, 0.002, 5, "ice")

    # --- output -----------------------------------------------------------
    def finish(self, width, depth):
        bmesh.ops.triangulate(self.bm, faces=[f for f in self.bm.faces if len(f.verts) > 4])
        spill = 0
        for v in self.bm.verts:  # pieces are jittered, the footprint is not negotiable
            if v.co.z < 2.2:
                x = max(-width / 2, min(width / 2, v.co.x))
                y = max(-depth / 2, min(depth / 2, v.co.y))
                spill = max(spill, abs(v.co.x - x), abs(v.co.y - y))
                v.co.x, v.co.y = x, y
            v.co.z = max(0, v.co.z)
        bmesh.ops.dissolve_degenerate(self.bm, dist=1e-5, edges=list(self.bm.edges))
        uv = self.bm.loops.layers.uv.new("UVMap")
        self.bm.normal_update()
        for face in self.bm.faces:
            n = [abs(c) for c in face.normal]
            axis = n.index(max(n))
            for loop in face.loops:
                x, y, z = loop.vert.co
                loop[uv].uv = ((y, z), (x, z), (x, y))[axis]
        used = sorted({f.material_index for f in self.bm.faces})
        for face in self.bm.faces:
            face.material_index = used.index(face.material_index)
        mesh = bpy.data.meshes.new(self.name)
        self.bm.to_mesh(mesh)
        self.bm.free()
        for i in used:
            mesh.materials.append(material(MATS[i]))
        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.scene.collection.objects.link(obj)
        obj["spill"] = spill
        return obj


def flat(z):
    return lambda u, v, h: Vector((u, v, z + h))


def face(origin, along, normal, lean=0.0):
    """Vertical face mapping for stones(); lean pulls it back per metre of height."""
    o, a, n = Vector(origin), Vector(along), Vector(normal)
    return lambda u, z, out: o + a * u + n * (out - lean * z) + Vector((0, 0, z))


# --- parts ----------------------------------------------------------------

def tas_bank(p):
    p.box((-1.2, 1.2), (-0.36, 0.42), (0, 0.5), "stone_dark", 0.02, 0)
    p.stones(face((-1.12, -0.36, 0), (1, 0, 0), (0, -1, 0)), 2.24, 0.45, 5, 2, ("stone_dark", "stone"))
    p.stones(face((1.12, 0.41, 0), (-1, 0, 0), (0, 1, 0)), 2.24, 0.56, 5, 2, ("stone", "stone_dark"))
    # Battered end blocks: the drawing's legs, carried up as arms so the ends give cover too.
    for s in (-1, 1):
        x = sorted((s * 1.5, s * 1.04))
        p.box(x, (-0.5, 0.03), (0, 0.46), "stone", 0.035, taper=(0.93, 0.95), shift=(-s * 0.02, 0.01))
        p.box(x, (0.05, 0.5), (0, 0.38), "stone_dark", 0.035, taper=(0.93, 0.97), shift=(-s * 0.02, 0))
        p.box(sorted((s * 1.46, s * 1.06)), (-0.47, 0.1), (0.46, 0.97), "stone", 0.045,
              taper=(0.86, 0.86), shift=(-s * 0.03, 0.05))
        p.box(sorted((s * 1.46, s * 1.06)), (0.06, 0.48), (0.38, 1.0), "stone", 0.04,
              taper=(0.86, 0.95), shift=(-s * 0.03, 0.0))
        p.snow(flat(0.985), sorted((s * 1.41, s * 1.08)), (-0.38, 0.43), 0.13, drip=0.17, lip=0.045)
    for a, b in ((-1.07, -0.36), (-0.34, 0.42), (0.44, 1.07)):
        p.box((a, b), (-0.47, 0.18), (0.43, 0.6 + p.j(0.015)), "stone", 0.03)
    for a, b in ((-1.07, -0.44), (-0.42, 0.3), (0.32, 1.07)):
        p.box((a, b), (0.1, 0.44), (0.56, 1.02 + p.j(0.02)), "stone", 0.045, shift=(0, 0.04),
              taper=(1, 0.82))
    p.snow(flat(1.015), (-1.06, 1.06), (0.16, 0.46), 0.13, drip=0.24, lip=0.05)
    p.snow(flat(0.595), (-0.98, 0.36), (-0.46, 0.1), 0.12, drip=0.12, ragged=0.05)
    p.snow(flat(0.595), (0.5, 1.02), (-0.46, 0.08), 0.11, drip=0.12, ragged=0.04)
    p.mound(flat(0.6), -0.6, 0.02, 0.32, 0.15, 0.2)
    p.mound(flat(0.6), 0.3, 0.02, 0.24, 0.14, 0.17)
    for x, y, a, b, h in ((-0.7, -0.42, 0.4, 0.1, 0.1), (0.5, -0.43, 0.3, 0.09, 0.08),
                          (0.3, 0.45, 0.5, 0.08, 0.11)):
        p.mound(flat(0), x, y, a, b, h)


def odun_istifi(p):
    p.box((-0.84, 0.84), (-0.33, 0.33), (0, 0.9), "timber_dark", 0, 0)
    # Split logs run through the depth; the sawn ends show on both long sides.
    z = 0.02
    for row, h in enumerate((0.27, 0.27, 0.26)):
        x = -0.87
        while x < 0.8:
            w = min(p.r.uniform(0.33, 0.46), 0.87 - x)
            if 0.87 - x - w < 0.24:
                w = 0.87 - x
            shape = p.r.choice((
                ((0, 0), (1, 0), (1, 0.8), (0.72, 1), (0.2, 0.97), (0, 0.75)),
                ((0, 0.06), (0.3, 0), (1, 0.03), (0.98, 0.88), (0.6, 1), (0.02, 0.95)),
                ((0.02, 0.2), (0.25, 0), (0.98, 0.02), (1, 0.95), (0.4, 1), (0, 0.9)),
            ))
            ends = (-0.42 + p.j(0.03), 0.42 + p.j(0.03))
            pts = [(x + 0.008 + (w - 0.016) * a, y, z + (h - 0.012) * b)
                   for y in ends for a, b in shape]
            p.hull(pts, "timber", 0.014)
            # A dark radial split on each sawn end.
            for y, s in zip(ends, (-1, 1)):
                c = Vector((x + w * 0.5, y + s * 0.004, z + h * 0.48))
                for a in (p.r.uniform(0.2, 1.2), p.r.uniform(2.2, 3.4), p.r.uniform(4.2, 5.4)):
                    way = Vector((math.cos(a), 0, math.sin(a)))
                    side = Vector((-way.z, 0, way.x)) * 0.005
                    tip = c + way * h * 0.36
                    p.hull([c + side, c - side, tip, c + Vector((0, -s * 0.03, 0)),
                            tip + Vector((0, -s * 0.03, 0))], "timber_dark")
            x += w
        z += h
    for sx in (-1, 1):
        for sy in (-1, 1):
            p.box(sorted((sx * 0.99, sx * 0.84)), sorted((sy * 0.5, sy * 0.36)), (0, 0.84),
                  "timber_dark", 0.015, 0.005, shift=(-sx * 0.05, -sy * 0.02))
        p.sweep([(sx * 0.92, -0.42, 0.3), (sx * 0.92, 0.42, 0.3)], 0.07, 0.11, "timber_dark")
    for sy in (-1, 1):
        p.sweep([(-0.88, sy * 0.455, 0.22), (0.88, sy * 0.455, 0.26)], 0.06, 0.1, "timber_dark")
        p.sweep([(-0.99, sy * 0.43, 0.89), (0.99, sy * 0.43, 0.89)], 0.13, 0.17, "timber_dark", 0.018)
        for x in (-0.88, 0.88):
            p.cone((x, sy * 0.485, 0.89), (x, sy * 0.4995, 0.89), 0.034, 0.024, 6, "metal")
    for sx in (-1, 1):
        p.sweep([(sx * 0.93, -0.36, 0.89), (sx * 0.93, 0.36, 0.89)], 0.13, 0.16, "timber_dark", 0.018)
    p.box((-0.9, 0.9), (-0.4, 0.4), (0.86, 0.95), "timber_dark", 0, 0)
    p.snow(lambda u, v, h: Vector((u, v, 0.965 + h * (1.35 - 0.8 * max(abs(u) / 0.93, abs(v) / 0.45)))),
           (-0.93, 0.93), (-0.45, 0.45), 0.16, step=0.24, lip=0.02, drip=0.06, ragged=0.03)
    for x, y, a, b, h in ((-0.5, -0.44, 0.34, 0.09, 0.09), (0.35, -0.45, 0.4, 0.08, 0.07),
                          (0.95, 0.1, 0.09, 0.3, 0.1), (-0.95, -0.1, 0.08, 0.3, 0.08),
                          (0.1, 0.45, 0.6, 0.08, 0.1)):
        p.mound(flat(0), x, y, a, b, h)


def towel(p, cx, cy, z, w, d, h):
    """One folded towel: a flattened C profile, open end toward -Y, extruded along X."""
    r = h / 2
    outline = [(-d / 2 + r * (1 - math.sin(a)), r + r * math.cos(a) * -1)
               for a in (0, math.pi / 4, math.pi / 2, 3 * math.pi / 4, math.pi)]
    outline += [(d / 2, h), (d / 2 + 0.008, h * 0.6), (-d / 2 + h * 0.55, h * 0.53),
                (-d / 2 + h * 0.55, h * 0.45), (d / 2 - 0.012, h * 0.4), (d / 2, 0)]
    n = len(outline)
    verts = [(cx + s * w / 2 + p.j(0.006), cy - y, z + zz) for s in (-1, 1) for y, zz in outline]
    p.add(verts, [tuple(range(n)), tuple(range(n, 2 * n))]
          + [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)], "towel")


def havlu_arabasi(p):
    x0, x1, hy = -0.95, 0.72, 0.4
    p.box((x0 + 0.1, x1 - 0.1), (-0.3, 0.3), (0.03, 0.34), "timber_dark", 0.02, 0)
    p.box((x0 + 0.04, x1 - 0.04), (-hy + 0.04, hy - 0.04), (0.3, 0.74), "timber_dark", 0, 0)
    for k in range(3):
        z = (0.41 + k * 0.155, 0.555 + k * 0.155)
        for s in (-1, 1):
            p.box((x0 + 0.04, x1 - 0.04), sorted((s * hy, s * (hy - 0.06))), z, "timber", 0.012, 0.005)
        for x in (x0, x1 - 0.06):
            p.box((x, x + 0.06), (-hy + 0.05, hy - 0.05), z, "timber", 0.012, 0.005)
    for s in (-1, 1):
        p.box((x0, x1), sorted((s * (hy + 0.04), s * (hy - 0.06))), (0.27, 0.41), "timber", 0.015, 0.004)
        p.snow(flat(0.41), (x0 + 0.15, x1 - 0.2), sorted((s * (hy + 0.035), s * (hy - 0.01))), 0.05,
               step=0.13, lip=0.012, drip=0.06)
    for x in (x0 - 0.02, x1 - 0.06):
        p.box((x, x + 0.08), (-hy, hy), (0.27, 0.41), "timber", 0.015, 0.004)
    for x in (x0 + 0.035, x1 - 0.035):
        for s in (-1, 1):
            y = s * (hy - 0.015)
            p.box((x - 0.08, x + 0.08), (y - 0.075, y + 0.075), (0.24, 0.93), "timber_dark", 0.016, 0.005)
            p.snow(flat(0.925), (x - 0.07, x + 0.07), (y - 0.065, y + 0.065), 0.07, lip=0.02, drip=0.08)
            for z in (0.35, 0.8):
                p.cone((x, y + s * 0.07, z), (x, y + s * 0.09, z), 0.022, 0.016, 6, "metal")
            # Chunky wheel
            wheel = Matrix.Translation((x - math.copysign(0.13, x), s * 0.445, 0.2)) @ Matrix.Rotation(
                math.pi / 2, 4, "X")
            p.lathe([(0.145, -0.05), (0.19, -0.05), (0.2, -0.035), (0.2, 0.035), (0.19, 0.05),
                     (0.145, 0.05)], 14, "stone_dark", wheel)
            p.cone(wheel @ Vector((0, 0, -0.03)), wheel @ Vector((0, 0, 0.03)), 0.15, 0.15, 14, "timber")
            for a in range(3):
                way = Matrix.Rotation(math.pi * a / 3, 4, "Z") @ Vector((0.142, 0, 0))
                p.sweep([wheel @ way, wheel @ -way], 0.035, 0.085, "timber_dark", 0, 0, up=(0, 1, 0))
            p.cone(wheel @ Vector((0, 0, -0.052)), wheel @ Vector((0, 0, 0.052)), 0.042, 0.042, 8, "metal")
    for s in (-1, 1):
        p.sweep([(x1 - 0.2, s * 0.27, 0.7), (0.98, s * 0.27, 0.93)], 0.075, 0.1, "timber", 0.014)
    p.sweep([(0.945, -0.36, 0.91), (0.945, 0.36, 0.91)], 0.06, 0.06, "timber_dark", 0.014)
    p.snow(flat(0.94), (0.92, 0.97), (-0.22, 0.12), 0.045, step=0.12, lip=0.01, drip=0.03)
    for cx, cy, w, d, count, top in ((-0.63, -0.17, 0.4, 0.33, 3, 1.08), (-0.63, 0.18, 0.42, 0.33, 4, 1.14),
                                     (-0.2, 0.18, 0.4, 0.33, 3, 1.12), (-0.2, -0.17, 0.38, 0.32, 3, 1.03),
                                     (0.22, 0.18, 0.38, 0.32, 3, 1.1)):
        h = (top - 0.74) / count
        for k in range(count):
            towel(p, cx + p.j(0.012), cy + p.j(0.01), 0.74 + k * h, w + p.j(0.015), d, h - 0.004)
    for i, (cx, cy, r) in enumerate(((0.16, -0.19, 0.14), (0.47, -0.2, 0.145), (0.53, 0.15, 0.13))):
        m = Matrix.Translation((cx, cy, 0.74)) @ Matrix.Rotation(p.j(0.3), 4, "Z")
        top = 0.3 - 0.02 * i
        p.lathe([(r * 0.84, 0), (r, top), (r - 0.03, top), (r - 0.045, top - 0.09), (0.01, top - 0.09),
                 (0.01, 0)], 11, "timber", m)
        for z, k in ((0.07, 0.89), (top - 0.07, 0.975)):
            p.lathe([(r * k - 0.02, z), (r * k + 0.01, z), (r * k + 0.012, z + 0.03),
                     (r * k - 0.02, z + 0.03)], 11, "metal", m)
        if i != 1:
            p.mound(flat(0.74 + top - 0.09), cx, cy, r - 0.05, r - 0.05, 0.075, 7)
    for x, y, a, b, h in ((-0.12, -0.3, 0.45, 0.19, 0.2), (-0.12, 0.3, 0.45, 0.19, 0.2),
                          (-0.86, 0, 0.12, 0.32, 0.18), (0.74, 0, 0.2, 0.36, 0.22)):
        p.mound(flat(0), x, y, a, b, h)


def havuz_duvari(p):
    big, thick = 5.2, 0.6
    arc = math.asin(2 / big)

    def bend(u, v, z):  # u along the wall (-2..2), v from the outer face inward
        a, r = u / 2 * arc, big - v
        return Vector((r * math.sin(a), big - 0.5 - r * math.cos(a), z))

    for i in range(8):
        p.box((-1.93 + i * 0.4825, -1.93 + (i + 1) * 0.4825), (0.09, thick - 0.09), (0, 0.82),
              "stone_dark", 0, 0, f=bend)
    mix = ("stone", "stone", "stone_dark")
    p.stones(lambda u, z, o: bend(u - 1.98, 0.09 - o, z), 3.96, 0.82, 7, 3, mix, 0.06)
    p.stones(lambda u, z, o: bend(1.98 - u, thick - 0.09 + o, z), 3.96, 0.82, 7, 3, mix, 0.06)
    for s in (-1, 1):
        p.stones(lambda u, z, o: bend(s * (1.93 + o), 0.06 + u, z), thick - 0.12, 0.82, 1, 3, mix, 0.05)
    x = -2.0
    for w in (0.62, 0.74, 0.6, 0.72, 0.66, 0.66):
        p.box((x + 0.008, x + w - 0.008), (0.0, thick), (0.81, 0.985 + p.j(0.012)), "stone", 0.03, 0.007,
              f=bend)
        x += w
    top = lambda u, v, h: bend(u, v, 0.985 + h)  # noqa: E731
    p.snow(top, (-1.93, -0.35), (0.0, thick), 0.15, drip=0.24, lip=0.055, ragged=0.04)
    p.snow(top, (0.62, 1.5), (0.02, thick), 0.14, drip=0.24, lip=0.055, ragged=0.06)
    p.mound(top, 0.1, 0.3, 0.22, 0.17, 0.11)
    p.mound(top, 1.78, 0.24, 0.14, 0.15, 0.09)
    for u, v, a, b, h in ((-1.2, 0.03, 0.4, 0.1, 0.12), (0.7, 0.05, 0.45, 0.08, 0.1),
                          (-0.4, thick, 0.7, 0.13, 0.15), (1.2, thick, 0.45, 0.1, 0.11)):
        p.mound(lambda q, w, z: bend(q, w, z), u, v, a, b, h)


def karli_kaya(p):
    # Offset rings joined by triangles read as the drawing's big diamond facets.
    n, verts = 7, []
    rings = ((0, 0.88), (0.75, 0.9), (1.5, 0.8), (2.2, 0.72), (2.85, 0.5))
    for k, (z, r) in enumerate(rings):
        for i in range(n):
            a = math.tau * (i + 0.5 * (k % 2) + p.j(0.12)) / n
            c, s = math.cos(a), math.sin(a)
            q = r / (c ** 4 + s ** 4) ** 0.25 * p.r.uniform(0.8, 1.04)
            verts.append((c * q, s * q, z + (p.j(0.24) if 0 < k < 4 else 0)))
    faces = [tuple(range(n)), tuple(range(4 * n, 5 * n))]
    for k in range(4):
        for i in range(n):
            a, b, c, d = k * n + i, k * n + (i + 1) % n, (k + 1) * n + i, (k + 1) * n + (i + 1) % n
            faces += [(a, b, d), (a, d, c)] if k % 2 else [(a, b, c), (b, d, c)]
    p.add(verts, faces, "stone")
    p.bm.faces.ensure_lookup_table()
    for i in range(2, 2 + 8 * n, 2):  # two triangles make one diamond
        if p.r.random() < 0.3:
            for k in (i, i + 1):
                p.bm.faces[k].material_index = MATS.index("stone_dark")
    p.drape(p.bm, 0, 0, 0.6, n=14, thick=0.09, peak=0.18)
    # Leaning crags against the pillar, each with its own cap
    for x, y, rx, ry, h in ((0.5, -0.56, 0.44, 0.38, 1.4), (-0.52, -0.58, 0.4, 0.36, 1.05),
                            (0.58, 0.5, 0.38, 0.42, 1.15), (-0.55, 0.52, 0.4, 0.4, 1.35)):
        crag = Part(f"crag{x}{y}")
        crag.rock((x, y, 0), rx, ry, h, "stone_dark", 6)
        p.drape(crag.bm, x, y, h * 0.3, n=8, thick=0.045, peak=0.09)
        p.merge(crag.bm, "stone_dark")
    for i in range(9):
        a = math.tau * (i + 0.5) / 9
        c, s = math.cos(a), math.sin(a)
        k = 0.79 / (c ** 4 + s ** 4) ** 0.25
        p.rock((c * k, s * k, 0), 0.31, 0.31, p.r.uniform(0.3, 0.42), p.r.choice(("stone", "stone_dark")), 6,
               ((0, 1), (0.6, 0.9), (1, 0.55)))
    # Snow shelf resting on the base boulders
    n, verts = 20, []
    for k, z in ((0.55, 0.2), (0.96, 0.34), (0.9, 0.5), (0.55, 0.72)):
        for i in range(n):
            a = math.tau * i / n
            c, s = math.cos(a), math.sin(a)
            q = k / (c ** 4 + s ** 4) ** 0.25 * p.r.uniform(0.93, 1.03)
            verts.append((c * q, s * q, z - (0.13 * p.r.random() if z == 0.34 else 0) + p.j(0.03)))
    p.add(verts, [(r * n + i, r * n + (i + 1) % n, (r + 1) % 4 * n + (i + 1) % n, (r + 1) % 4 * n + i)
                  for r in range(4) for i in range(n)], "snow")


def sicak_havuz(p):
    rim = 0.78
    turns = [Matrix.Rotation(math.pi / 2 * k, 3, "Z") for k in range(4)]
    for m in turns:
        spin = lambda x, y, z, m=m: m @ Vector((x, y, z))  # noqa: E731
        p.box((-2.93, 2.93 - rim), (-2.93, -3 + rim + 0.03), (0, 0.36), "stone_dark", 0, 0, f=spin)
        p.stones(lambda u, z, o: spin(u - 2.98, -2.93 - o, z), 5.96, 0.35, 7, 1,
                 ("stone", "stone", "stone_dark"), 0.055)
        x = -3.0
        widths = [p.r.uniform(0.85, 1.25) for _ in range(5)]
        scale = (6 - rim) / sum(widths)
        for w in widths:
            w *= scale
            p.box((x + 0.01, x + w - 0.01), (-3.0, -3 + rim + p.j(0.03)), (0.335, 0.5 + p.j(0.012)), "stone",
                  0.03, 0.01, f=spin)
            x += w
        # Inner ledge just above the waterline
        p.box((-3 + rim, 3 - rim), (-3 + rim - 0.05, -3 + rim + 0.13), (0.1, 0.385), "stone_dark", 0.02, 0.01,
              f=spin)
    size, n, verts = 3 - rim + 0.02, 7, []
    for i in range(n + 1):
        for k in range(n + 1):
            edge = i in (0, n) or k in (0, n)
            verts.append((-size + 2 * size * i / n + (0 if edge else p.j(0.2)),
                          -size + 2 * size * k / n + (0 if edge else p.j(0.2)),
                          0.36 + (0 if edge else p.j(0.05))))
    faces = []
    for i in range(n):
        for k in range(n):
            a, b = i * (n + 1) + k, (i + 1) * (n + 1) + k
            faces += [(a, b, b + 1), (a, b + 1, a + 1)] if (i + k) % 2 else [(a, b, a + 1), (b, b + 1, a + 1)]
    base = len(verts)  # closed underneath so normals resolve upward
    verts += [(-size, -size, 0.05), (size, -size, 0.05), (size, size, 0.05), (-size, size, 0.05)]
    rows = [[i * (n + 1) for i in range(n + 1)], [n * (n + 1) + k for k in range(n + 1)],
            [i * (n + 1) + n for i in range(n, -1, -1)], [k for k in range(n, -1, -1)]]
    faces += [(*row, base + (s + 1) % 4, base + s) for s, row in enumerate(rows)]
    faces.append((base, base + 1, base + 2, base + 3))
    p.add(verts, faces, "water")
    top = flat(0.5)
    p.snow(top, (-3.0, -2.25), (-3.0, -1.9), 0.13, drip=0.2, step=0.22, ragged=0.1)
    p.snow(top, (-1.9, 0.6), (2.28, 2.98), 0.14, drip=0.13, step=0.26, ragged=0.12)
    p.snow(top, (-2.98, -2.26), (0.1, 2.2), 0.14, drip=0.13, step=0.26, ragged=0.12)
    p.snow(top, (2.24, 3.0), (0.3, 1.9), 0.13, drip=0.2, step=0.22, ragged=0.12)
    p.snow(top, (2.3, 3.0), (-3.0, -2.45), 0.11, drip=0.16, step=0.2, ragged=0.1)
    for x, y, a, b in ((0.2, -2.6, 0.38, 0.2), (0.9, -2.7, 0.2, 0.13), (2.6, -0.9, 0.2, 0.32),
                       (1.7, 2.6, 0.4, 0.22), (-2.6, -1.0, 0.2, 0.36)):
        p.mound(top, x, y, a, b, 0.085)

    rocks = Part("rocks")
    for i, (x, y, r, h) in enumerate(((-2.5, 2.5, 0.5, 1.15), (-1.85, 2.62, 0.4, 0.82), (-2.62, 1.85, 0.4, 0.86),
                                      (-1.2, 2.66, 0.36, 0.55), (-2.66, 1.2, 0.36, 0.52),
                                      (-0.6, 2.7, 0.28, 0.32), (-2.7, 0.6, 0.28, 0.3))):
        crag = Part(f"poolcrag{i}")
        crag.rock((x, y, 0.42), r, r, h, "stone", 7)
        rocks.drape(crag.bm, x, y, h * 0.42, n=9, thick=0.05, peak=0.08)
        rocks.merge(crag.bm, "stone_dark" if i in (1, 2, 5) else "stone")
    return [rocks]


def kopru(p):
    deck = lambda y: 0.06 + 0.055 * (1 - (y / 4) ** 2)  # noqa: E731
    count = 24
    for i in range(count):
        y0, y1 = -3.97 + i * 7.94 / count, -3.97 + (i + 1) * 7.94 / count
        half = 1.36 if max(abs(y0), abs(y1)) > 3.38 else 1.62
        z = deck((y0 + y1) / 2)
        p.box((-half + p.j(0.02), half + p.j(0.02)), (y0 + 0.012, y1 - 0.012), (0, z + p.j(0.005)),
              "timber", 0.014, 0.003)
    p.box((-1.5, 1.5), (-3.9, 3.9), (0, 0.05), "timber_dark", 0, 0)
    ys = [-3.45 + 6.9 * i / 10 for i in range(11)]
    curve = lambda y: 1 - (y / 3.45) ** 2  # noqa: E731
    for s in (-1, 1):
        x = s * 1.74
        # Arched side beam swelling out of the ground, as far as a flat deck allows
        p.sweep([(x, y, 0.12 + 0.14 * curve(y)) for y in ys], 0.2, 0.2, "timber_dark")
        rail = lambda y: 0.6 + 0.2 * curve(y)  # noqa: E731
        p.sweep([(x, y, rail(y)) for y in ys], 0.15, 0.13, "timber")
        for y in (-1.75, 0, 1.75):
            p.box((x - 0.08, x + 0.08), (y - 0.09, y + 0.09), (0.1, rail(y) - 0.03), "timber_dark", 0.014, 0.005)
            p.cone((x + s * 0.08, y, 0.28), (x + s * 0.13, y, 0.28), 0.045, 0.035, 6, "metal")
        for y in (-1.75, 1.75):
            for d in (-0.62, 0.62):
                p.sweep([(x, y + d, 0.22), (x, y + d * 0.1, rail(y) - 0.09)], 0.08, 0.1, "timber_dark")
        for a, b in ((-3.3, -1.1), (-0.75, 1.6), (2.0, 3.3)):
            p.snow(lambda u, v, h: Vector((x + u, v, rail(v) + 0.062 + h)), (-0.075, 0.075), (a, b), 0.085,
                   step=0.2, lip=0.022, drip=0.1)
        for e in (-1, 1):
            cx, cy = s * 1.69, e * 3.69
            for part, mat in (((-0.31, 0.02), "stone_dark"), ((0.03, 0.31), "stone")):
                p.box((cx + part[0], cx + part[1]), (cy - 0.31, cy + 0.31), (0, 0.24), mat, 0.03, 0.01,
                      taper=(0.94, 0.88), shift=(0.01 if part[0] < 0 else -0.01, 0))
            p.box((cx - 0.3, cx + 0.3), (cy - 0.3, cy + 0.3), (0.23, 0.45), "stone", 0.035, 0.012)
            p.snow(flat(0.44), (cx - 0.29, cx + 0.29), (cy - 0.29, cy + 0.29), 0.12, drip=0.15, ragged=0.03,
                   lip=0.03)
            px, py = s * 1.72, e * 3.6
            p.box((px - 0.13, px + 0.13), (py - 0.13, py + 0.13), (0.4, 0.86), "timber_dark", 0.022, 0.008)
            p.snow(flat(0.855), (px - 0.12, px + 0.12), (py - 0.12, py + 0.12), 0.11, lip=0.03, drip=0.09)
        # Snow swept to the deck edges, clear of the walking line
        for a, b, w in ((-3.35, -1.5, 0.55), (-1.3, 0.9, 0.38), (1.3, 3.35, 0.6)):
            p.snow(lambda u, v, h: Vector((u, v, deck(v) + h)), sorted((s * 1.64, s * (1.64 - w))),
                   (a, b), 0.035, step=0.2, lip=0.02, drip=0.02, ragged=0.24)


def fener(p):
    for sx in (-1, 1):
        for sy in (-1, 1):
            k = 0.06 * sx * sy
            p.box(sorted((sx * 0.5, k + sx * 0.008)), sorted((sy * 0.5, sy * 0.008)), (0, 0.19 + p.j(0.012)),
                  "stone" if sx == sy else "stone_dark", 0.025, 0.006, taper=(0.95, 0.95))
    p.box((-0.32, 0.32), (-0.32, 0.32), (0.17, 0.36), "stone", 0.03, 0.01, taper=(0.93, 0.93))
    z, half = 0.35, 0.25
    for row, h in enumerate((0.4, 0.36, 0.32)):
        top = half - 0.035
        split = (0.06, -0.08, 0.04)[row]
        for (a, b), mat in (((-half, split - 0.006), "stone"), ((split + 0.006, half), "stone_dark")):
            p.box((a, b), (-half, half), (z, z + h - 0.008), mat, 0.022, 0.005, taper=(top / half, top / half),
                  shift=(-(a + b) / 2 * (1 - top / half), 0))
        z, half = z + h, top + 0.008
    # Timber stay let into the masonry
    p.sweep([(0.2, -0.235, 0.78), (0.14, -0.2, 1.43)], 0.085, 0.05, "timber", 0.01, up=(0, 1, 0))
    p.sweep([(-0.2, 0.235, 0.78), (-0.14, 0.2, 1.43)], 0.085, 0.05, "timber", 0.01, up=(0, 1, 0))
    p.box((-0.2, 0.2), (-0.2, 0.2), (1.4, 1.52), "stone_dark", 0.015, 0.004, taper=(1.6, 1.6))
    p.box((-0.38, 0.38), (-0.38, 0.38), (1.51, 1.65), "stone", 0.03, 0.01)
    lo, hi = 0.25, 0.33
    for sx in (-1, 1):
        for sy in (-1, 1):
            p.sweep([(sx * lo, sy * lo, 1.62), (sx * hi, sy * hi, 2.42)], 0.095, 0.095, "timber", 0.014)
    for z, k in ((1.69, lo + 0.005), (2.37, hi - 0.005)):
        for s in (-1, 1):
            p.sweep([(-k, s * k, z), (k, s * k, z)], 0.065, 0.075, "timber_dark", 0.01)
            p.sweep([(s * k, -k, z), (s * k, k, z)], 0.065, 0.075, "timber_dark", 0.01)
    p.hull([(sx * k, sy * k, z) for z, k in ((1.66, 0.225), (2.4, 0.295)) for sx in (-1, 1) for sy in (-1, 1)]
           + [(s * 0.29 * a, s * 0.29 * b, 2.0) for s in (-1, 1) for a, b in ((1, 0), (0, 1))], "glow")
    eave = 0.52
    p.hull([(sx * k, sy * k, z) for z, k in ((2.4, eave - 0.03), (2.45, eave - 0.02), (2.64, 0.2))
            for sx in (-1, 1) for sy in (-1, 1)], "timber_dark")
    for s in (-1, 1):
        for a, b in (((-eave, s * eave), (eave, s * eave)), ((s * eave, -eave), (s * eave, eave))):
            mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)
            p.sweep([(*a, 2.38), (*mid, 2.42), (*b, 2.38)], 0.08, 0.12, "timber")
    roof = lambda u, v, h: Vector((u, v, 2.5 - 0.06 * min(abs(u), abs(v)) / eave  # noqa: E731
                                   + 0.2 * (1 - max(abs(u), abs(v)) / eave) + h))
    p.snow(roof, (-eave, eave), (-eave, eave), 0.3, step=0.26, lip=0.06, drip=0.11)
    for x, y, h in ((-0.56, -0.5, 0.26), (-0.2, -0.585, 0.16), (0.57, -0.42, 0.2), (0.585, 0.15, 0.14),
                    (0.5, 0.56, 0.22), (-0.585, 0.2, 0.17), (0.1, 0.585, 0.15)):
        p.icicle((x, y, 2.44), h)
    low = flat(0.19)
    p.snow(low, (-0.49, 0.49), (-0.49, -0.29), 0.075, step=0.15, lip=0.008, drip=0.07, ragged=0.04)
    p.snow(low, (0.3, 0.49), (-0.25, 0.49), 0.075, step=0.15, lip=0.008, drip=0.07, ragged=0.04)
    p.snow(low, (-0.49, -0.3), (-0.2, 0.42), 0.085, step=0.15, lip=0.008, drip=0.07, ragged=0.04)
    for x, y in ((-0.3, -0.3), (0.3, -0.3), (0.3, 0.3), (-0.3, 0.3)):
        p.mound(flat(0.2), x, y, 0.13, 0.13, 0.2, 7)
    for x, y in ((-0.4, -0.3), (0.42, -0.26)):
        for k in range(3):
            lean = Vector((p.j(0.07), p.j(0.07), p.r.uniform(0.18, 0.28)))
            p.cone((x, y, 0.2), Vector((x, y, 0.2)) + lean, 0.011, 0.003, 4, "timber_dark")


def cam(p):
    # Flared trunk
    n, verts = 9, []
    rows = ((0, 0.37), (0.14, 0.27), (0.45, 0.2), (1.4, 0.17), (4.3, 0.05))
    for z, r in rows:
        for i in range(n):
            k = r * ((1.18 if i % 2 else 0.84) if z < 0.4 else p.r.uniform(0.93, 1.07))
            verts.append((k * math.cos(math.tau * i / n), k * math.sin(math.tau * i / n), z))
    p.add(verts, [tuple(range(n)), tuple(range(4 * n, 5 * n))]
          + [(r * n + i, r * n + (i + 1) % n, (r + 1) * n + (i + 1) % n, (r + 1) * n + i)
             for r in range(4) for i in range(n)], "timber_dark")

    def blade(angle, reach, z_in, z_tip, half, cols, ends, rows, lift, thick, mat):
        """Roof-folded bough: columns across, rows out along it, toothed at the tip."""
        out = Vector((math.cos(angle), math.sin(angle), 0))
        side = Vector((-out.y, out.x, 0))
        top, bottom = [], []
        for r, s in enumerate(rows):
            for t, e in zip(cols, ends):
                q = s * (e if r == len(rows) - 1 else 1)
                width = half * (0.32 + 0.68 * min(1, q * 1.35))
                z = z_in + (z_tip - z_in) * (0.35 * q + 0.65 * q * q) - 0.36 * width * abs(t) ** 1.4
                point = out * (0.06 + (reach - 0.06) * q) + side * width * t
                rim = abs(t) == 1 or r == len(rows) - 1
                top.append(point + Vector((0, 0, z + lift * (0.45 if rim else 1) + p.j(0.012))))
                bottom.append(point * (0.985 if rim else 1) + Vector((0, 0, z - thick)))
        c, m = len(cols), len(top)
        faces = []
        for r in range(len(rows) - 1):
            for k in range(c - 1):
                a = r * c + k
                quad = (a, a + 1, a + c + 1, a + c)
                split = ((0, 1, 2), (0, 2, 3)) if k < c // 2 else ((0, 1, 3), (1, 2, 3))
                faces += [tuple(quad[i] for i in tri) for tri in split]
                faces.append(tuple(m + i for i in quad))
        ring = (list(range(c)) + [r * c + c - 1 for r in range(1, len(rows))]
                + [m - 1 - k for k in range(1, c)] + [r * c for r in range(len(rows) - 2, 0, -1)])
        faces += [(a, b, m + b, m + a) for a, b in zip(ring, ring[1:] + ring[:1])]
        p.add(top + bottom, faces, mat)

    spin = 0.2
    for z_tip, reach, rise, count in ((0.9, 1.0, 1.0, 7), (1.7, 0.86, 1.05, 7), (2.5, 0.68, 1.05, 6),
                                      (3.25, 0.5, 1.0, 5)):
        spin += 0.45
        for i in range(count):
            a = spin + math.tau * (i + p.j(0.1)) / count
            r = reach * p.r.uniform(0.9, 1.0)
            z = z_tip + (0.1 if i % 2 else -0.06) + p.j(0.05)
            half = reach * math.tan(math.pi / count) * 0.98
            blade(a, r, z_tip + rise, z, half, (-1, -0.66, -0.33, 0, 0.33, 0.66, 1),
                  (0.74, 0.92, 0.82, 1.0, 0.82, 0.92, 0.74), (0.0, 0.5, 1.0), 0.0, 0.06, "leaf")
            blade(a, r, z_tip + rise, z, half * 0.93, (-1, -0.5, 0, 0.5, 1),
                  (0.86, 0.98, 1.0 + p.j(0.05), 0.95, 0.84), (0.0, 0.42, 0.8), 0.1, 0.01, "snow")
    # Crown: snow cone with a toothed hem over a leaf cone
    for r, z0, z1, mat, m in ((0.37, 3.98, 4.85, "leaf", 10), (0.34, 4.16, 5.0, "snow", 10)):
        ring = [((r * (1.06 if i % 2 else 0.95)) * math.cos(math.tau * i / m),
                 (r * (1.06 if i % 2 else 0.95)) * math.sin(math.tau * i / m),
                 z0 - (0.13 if i % 2 else -0.03)) for i in range(m)]
        mid = [(x * 0.52, y * 0.52, z0 + (z1 - z0) * 0.5) for x, y, _ in ring]
        p.add(ring + mid + [(0, 0, z1), (0, 0, z0 + 0.12)],
              [(i, (i + 1) % m, m + (i + 1) % m, m + i) for i in range(m)]
              + [(m + i, m + (i + 1) % m, 2 * m) for i in range(m)]
              + [(i, (i + 1) % m, 2 * m + 1) for i in range(m)], mat)
    # Snow ring with a melt hollow round the trunk
    n, verts = 16, []
    for r, z in ((1.0, 0.0), (0.93, 0.1), (0.68, 0.19), (0.4, 0.09), (0.25, 0.0)):
        for i in range(n):
            a = math.tau * i / n
            k = r * p.r.uniform(0.92, 1.0)
            verts.append((k * math.cos(a), k * math.sin(a), z * p.r.uniform(0.8, 1.15)))
    p.add(verts, [(r * n + i, r * n + (i + 1) % n, (r + 1) % 5 * n + (i + 1) % n, (r + 1) % 5 * n + i)
                  for r in range(5) for i in range(n)], "snow")


PARTS = {  # key: (builder, width, depth, solid up to)
    "tas_bank": (tas_bank, 3, 1, 0.98), "odun_istifi": (odun_istifi, 2, 1, 0.98),
    "havlu_arabasi": (havlu_arabasi, 2, 1, 0.98), "havuz_duvari": (havuz_duvari, 4, 1, 0.98),
    "karli_kaya": (karli_kaya, 2, 2, 2.2), "sicak_havuz": (sicak_havuz, 6, 6, 0.48),
    "kopru": (kopru, 4, 8, 0), "fener": (fener, 1, 1, 0), "cam": (cam, 2, 2, 0),
}


def solidity(obj, width, depth, height):
    """Share of level rays through the middle 90 % that the mesh stops, from the front and the side."""
    tree = BVHTree.FromObject(obj, bpy.context.evaluated_depsgraph_get())
    result = []
    for span, start, way in ((width, lambda t, z: (t, -9, z), (0, 1, 0)),
                             (depth, lambda t, z: (-9, t, z), (1, 0, 0))):
        hits = [tree.ray_cast(start(span * (i / 40 - 0.5) * 0.9, 0.03 + (height - 0.03) * k / 30), way)[0]
                is not None for i in range(41) for k in range(31)]
        result.append(100 * sum(hits) / len(hits))
    return result


def report(key, objects, width, depth, solid):
    corners = [v.co for o in objects for v in o.data.vertices]
    low = [min(c[i] for c in corners) for i in range(3)]
    high = [max(c[i] for c in corners) for i in range(3)]
    under = [c for c in corners if c.z < 2.2]
    assert max(abs(c.x) for c in under) <= width / 2 + 1e-4, key
    assert max(abs(c.y) for c in under) <= depth / 2 + 1e-4, key
    assert abs(low[2]) < 1e-4, key
    tris = sum(len(p.vertices) - 2 for o in objects for p in o.data.polygons)
    assert tris <= 6500, (key, tris)
    size = [round(b - a, 2) for a, b in zip(low, high)]
    text = f"KIT {key}: size {size}, {tris} tris, trimmed {max(o['spill'] for o in objects):.3f}"
    if solid:
        text += ", solid front/side %.1f/%.1f %%" % tuple(solidity(objects[0], width, depth, solid))
    print(text, flush=True)


def export(key, objects):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    result = bpy.ops.export_scene.fbx(
        filepath=str(OUTPUT / f"{key}.fbx"), use_selection=True,
        object_types={"MESH"}, axis_forward="-Z", axis_up="Y",
        bake_space_transform=True, global_scale=1.0, apply_scale_options="FBX_SCALE_UNITS",
        add_leaf_bones=False, bake_anim=False,
    )
    assert result == {"FINISHED"}, key


def sheet(built):
    """Three pairs per row: concept on the left, model on the right."""
    scene = bpy.context.scene
    size = 512
    world = bpy.data.worlds.new("Studio")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.62, 0.7, 0.85, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.42
    scene.world = world
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
    sun.data.energy, sun.data.angle, sun.data.color = 2.1, 0.05, (1, 0.94, 0.86)
    sun.rotation_euler = Vector((0.45, 0.55, -1)).to_track_quat("-Z", "Y").to_euler()
    scene.collection.objects.link(sun)
    bpy.ops.mesh.primitive_plane_add(size=300, location=(0, 0, -0.005))
    ground = bpy.data.materials.new("Ground")
    ground.diffuse_color = (0.4, 0.41, 0.45, 1)
    ground.use_nodes = True
    ground.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.4, 0.41, 0.45, 1)
    bpy.context.object.data.materials.append(ground)
    camera = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    camera.data.type = "ORTHO"
    scene.collection.objects.link(camera)
    scene.camera = camera
    text = bpy.data.objects.new("Label", bpy.data.curves.new("Label", "FONT"))
    text.data.align_x = "CENTER"
    label = bpy.data.materials.new("Label")
    label.use_nodes = True
    label.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.01, 0.01, 0.02, 1)
    text.data.materials.append(label)
    text.parent = camera
    scene.collection.objects.link(text)
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.view_settings.view_transform = "Standard"
    scene.render.resolution_x = scene.render.resolution_y = size
    scene.render.resolution_percentage = 100
    rows = math.ceil(len(built) / 3)
    canvas = np.ones((rows * size, 6 * size, 4), dtype=np.float32)
    way = Vector((0.75, -1, 0.85)).normalized()
    turn = way.to_track_quat("Z", "Y")
    for obj in (o for objects in built.values() for o in objects):
        obj.hide_render = True
    with tempfile.TemporaryDirectory() as temp:
        for i, (key, objects) in enumerate(built.items()):
            for obj in objects:
                obj.hide_render = False
            seen = [turn.inverted() @ v.co for o in objects for v in o.data.vertices]
            low = Vector(min(c[a] for c in seen) for a in range(3))
            high = Vector(max(c[a] for c in seen) for a in range(3))
            scale = max(high.x - low.x, (high.y - low.y) * 1.12) * 1.14
            camera.data.ortho_scale = scale
            camera.rotation_euler = turn.to_euler()
            camera.location = turn @ ((low + high) / 2 - Vector((0, scale * 0.04, 0))) + way * 40
            text.data.body = key
            text.data.size = scale * 0.06
            text.location = (0, -scale * 0.475, -2)
            path = Path(temp) / f"{key}.png"
            scene.render.filepath = str(path)
            bpy.ops.render.render(write_still=True)
            for obj in objects:
                obj.hide_render = True
            top, left = (rows - 1 - i // 3) * size, i % 3 * 2 * size
            for offset, source in ((0, THEME / "img" / f"{key}.jpg"), (size, path)):
                image = bpy.data.images.load(str(source))
                image.scale(size, size)
                pixels = np.empty(size * size * 4, dtype=np.float32)
                image.pixels.foreach_get(pixels)
                canvas[top:top + size, left + offset:left + offset + size] = pixels.reshape(size, size, 4)
    result = bpy.data.images.new("Sheet", 6 * size, rows * size)
    result.pixels.foreach_set(canvas.ravel())
    result.filepath_raw = str(THEME / "models_props.png")
    result.file_format = "PNG"
    result.save()


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    keys = [a for a in args if a != "--sheet"] or list(PARTS)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    OUTPUT.mkdir(parents=True, exist_ok=True)
    built = {}
    for key in keys:
        build, width, depth, solid = PARTS[key]
        part = Part(key)
        extra = build(part) or []
        objects = [p.finish(width, depth) for p in [part, *extra]]
        for child in objects[1:]:
            child.parent = objects[0]
        bpy.context.view_layer.update()
        report(key, objects, width, depth, solid)
        export(key, objects)
        built[key] = objects
    if not args or "--sheet" in args:
        sheet(built)


if __name__ == "__main__":
    main()
