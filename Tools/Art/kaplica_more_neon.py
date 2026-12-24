"""Build Kaplica batch-2 parts 38-47 (neon) FBXs and preview sheet.

blender -b --factory-startup -P Tools/Art/kaplica_more_neon.py [-- key ...]
Naming keys rebuilds only those and skips the sheet unless --sheet is also given.
"""

import math
import sys
import tempfile
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

ART_DIR = Path(__file__).resolve().parent
if str(ART_DIR) not in sys.path:
    sys.path.insert(0, str(ART_DIR))

import kaplica_buildings as kb
import kaplica_props as kp

PREVIEW = kp.THEME / "more_neon.png"


# --- shared geometry helpers ----------------------------------------------

def loft_rings(p, rings, mat, bot_apex=None, top_apex=None, tri_mode="alt"):
    """Closed faceted solid lofted through equal-length point rings."""
    r_count = len(rings)
    n = len(rings[0])
    verts = [Vector(pt) for ring in rings for pt in ring]
    faces = []
    for r in range(r_count - 1):
        for i in range(n):
            j = (i + 1) % n
            a, b = r * n + i, r * n + j
            c, d = (r + 1) * n + i, (r + 1) * n + j
            if tri_mode == "alt":
                faces += [(a, b, d), (a, d, c)] if (r + i) % 2 == 0 else [(a, b, c), (b, d, c)]
            else:
                faces.append((a, b, d, c))
    if bot_apex is not None:
        bi = len(verts)
        verts.append(Vector(bot_apex))
        faces += [(bi, (i + 1) % n, i) for i in range(n)]
    else:
        faces.append(tuple(reversed(range(n))))
    top_off = (r_count - 1) * n
    if top_apex is not None:
        ti = len(verts)
        verts.append(Vector(top_apex))
        faces += [(top_off + i, top_off + (i + 1) % n, ti) for i in range(n)]
    else:
        faces.append(tuple(range(top_off, top_off + n)))
    p.add(verts, faces, mat)


def grid_slab(p, top, bottom, mat):
    """Closed triangulated faceted slab between two equally sized 2D grids."""
    rows, cols = len(top), len(top[0])
    off = rows * cols
    verts = [Vector(pt) for row in top for pt in row] + [Vector(pt) for row in bottom for pt in row]
    faces = []
    for r in range(rows - 1):
        for c in range(cols - 1):
            a, b = r * cols + c, (r + 1) * cols + c
            if (r + c) % 2:
                faces += [(a, b, b + 1), (a, b + 1, a + 1)]
            else:
                faces += [(a, b, a + 1), (b, b + 1, a + 1)]
            faces.append((a + off, a + 1 + off, b + 1 + off, b + off))
    for r in range(rows - 1):
        a, b = r * cols, (r + 1) * cols
        faces.append((a, a + off, b + off, b))
        a, b = r * cols + cols - 1, (r + 1) * cols + cols - 1
        faces.append((b, b + off, a + off, a))
    for c in range(cols - 1):
        faces.append((c + 1, c + 1 + off, c + off, c))
        a = (rows - 1) * cols + c
        faces.append((a, a + off, a + 1 + off, a + 1))
    p.add(verts, faces, mat)


def facet_sphere(p, center, rx, ry, rz, n, lat_count, mat, jit=0.012, z_floor=None):
    """Closed faceted low-poly ellipsoid with optional flat ground cut."""
    cx, cy, cz = center
    rings = []
    for k in range(1, lat_count):
        phi = -math.pi / 2 + math.pi * k / lat_count
        sp, cp = math.sin(phi), math.cos(phi)
        z = cz + rz * sp
        if z_floor is not None and z < z_floor + 0.015:
            continue
        ring = []
        for i in range(n):
            a = math.tau * (i + 0.5 * (k % 2)) / n + p.j(0.08)
            rad = 1.0 + p.j(jit / max(rx, ry, 0.1))
            ring.append(Vector((
                cx + rx * cp * rad * math.cos(a),
                cy + ry * cp * rad * math.sin(a),
                z + p.j(jit * 0.5),
            )))
        rings.append(ring)
    if z_floor is not None:
        base_r = max(0.08, math.sqrt(max(0.05, 1.0 - ((z_floor - cz) / rz) ** 2)))
        floor_ring = [
            Vector((
                cx + rx * base_r * 0.92 * math.cos(math.tau * i / n),
                cy + ry * base_r * 0.92 * math.sin(math.tau * i / n),
                z_floor,
            ))
            for i in range(n)
        ]
        rings.insert(0, floor_ring)
        bot_apex = None
    else:
        bot_apex = Vector((cx, cy, cz - rz))
    top_apex = Vector((cx, cy, cz + rz))
    loft_rings(p, rings, mat, bot_apex=bot_apex, top_apex=top_apex, tri_mode="alt")


def merge_kb(part, data):
    """Copy a kaplica_buildings.Mesh into a kaplica_props.Part preserving outward winding."""
    vmap = [part.bm.verts.new(v) for v in data.v]
    for face, mi in zip(data.f, data.m):
        fverts = [vmap[i] for i in face]
        if len(set(fverts)) < 3:
            continue
        try:
            f = part.bm.faces.new(fverts)
            f.material_index = kp.MATS.index(kb.NAMES[mi])
        except ValueError:
            pass


def grass_tuft(p, cx, cy, z=0.0, blades=4, h=0.22):
    """Small faceted winter shrub/grass tuft."""
    for i in range(blades):
        a = math.tau * (i + p.j(0.25)) / blades
        lean = p.r.uniform(0.07, 0.13)
        tall = h * p.r.uniform(0.75, 1.15)
        bx, by = cx + math.cos(a) * 0.02, cy + math.sin(a) * 0.02
        p.cone((bx, by, z), (bx + math.cos(a) * lean, by + math.sin(a) * lean, z + tall),
               0.02, 0.003, 4, "leaf")


# --- 38 korkuluk (4x1, low solid wooden fence panel) ----------------------

def korkuluk(p):
    # Solid inner timber core guarantees zero see-through gaps below 1.0 m.
    p.box((-1.92, 1.92), (-0.11, 0.11), (0.0, 0.99), "timber_dark", 0.0, 0.0)

    # Heavy beveled end posts.
    for sx in (-1, 1):
        x0, x1 = sorted((sx * 1.56, sx * 1.99))
        p.box((x0, x1), (-0.23, 0.23), (0.0, 1.07), "timber", 0.024, 0.006, taper=(0.97, 0.97))
        # Subtle recessed grain groove on outer face of each post.
        gx = sx * 1.77
        p.box((gx - 0.025, gx + 0.025), (-0.24, 0.24), (0.04, 1.04), "timber_dark", 0.004, 0.002)
        # Chunky snow cap on post top (stays <= 1.15 m).
        p.snow(kp.flat(1.065), (x0 + 0.02, x1 - 0.02), (-0.21, 0.21), 0.075,
               step=0.14, lip=0.022, drip=0.06)

    # Bottom sill beam (split slightly off-center with a chunky joint like the concept).
    for a, b in ((-1.58, 0.06), (0.08, 1.58)):
        p.box((a, b), (-0.19, 0.19), (0.0, 0.20 + p.j(0.006)), "timber", 0.02, 0.006)

    # Top heavy cap rail (reaches 1.00 m).
    p.box((-1.59, 1.59), (-0.20, 0.20), (0.81, 1.00), "timber", 0.022, 0.006)

    # Horizontal panel planks + bold chevron diagonal braces on both front (-Y) and back (+Y).
    for sy in (-1, 1):
        y_in, y_out = sorted((sy * 0.09, sy * 0.155))
        for z0, z1 in ((0.20, 0.40), (0.405, 0.61), (0.615, 0.81)):
            split = p.j(0.28)
            p.box((-1.57, split - 0.006), (y_in, y_out), (z0, z1), "timber", 0.012, 0.004)
            p.box((split + 0.006, 1.57), (y_in, y_out), (z0, z1), "timber", 0.012, 0.004)

        # Wide V-chevron braces meeting at bottom center, matching korkuluk.jpg.
        yb = sy * 0.172
        p.sweep([(-1.26, yb, 0.82), (0.02, yb, 0.14)], 0.075, 0.13, "timber", 0.014, 0.003)
        p.sweep([(0.06, yb, 0.14), (1.30, yb, 0.82)], 0.075, 0.13, "timber", 0.014, 0.003)
        # Lower scarf accent strut on the left half like the drawing.
        p.sweep([(-1.52, sy * 0.175, 0.25), (-0.42, sy * 0.175, 0.09)], 0.06, 0.095, "timber", 0.012, 0.003)

        # Metal fasteners where rails meet the end posts.
        for sx in (-1, 1):
            for z in (0.14, 0.90):
                p.cone((sx * 1.50, sy * 0.18, z), (sx * 1.50, sy * 0.215, z), 0.022, 0.015, 6, "metal")

    # Thick sculpted snow patches along the top rail (staying <= 1.13 m).
    for a, b, h in ((-1.48, -0.78, 0.085), (-0.52, 0.18, 0.095), (0.38, 1.38, 0.085)):
        p.snow(kp.flat(0.995), (a, b), (-0.19, 0.19), h, step=0.22, lip=0.03, drip=0.10, ragged=0.025)

    # Low snow drifts tucked along the foot.
    for x, y, rx, ry, h in (
        (-1.10, -0.25, 0.52, 0.14, 0.12), (0.35, -0.26, 0.65, 0.15, 0.14),
        (1.35, -0.24, 0.42, 0.13, 0.10), (-0.75, 0.25, 0.68, 0.15, 0.13),
        (0.85, 0.25, 0.60, 0.14, 0.12),
    ):
        p.mound(kp.flat(0.0), x, y, rx, ry, h, n=8)


# --- 39 kar_yigini (4x1, long faceted snow bank with shovel) --------------

def kar_yigini(p):
    # Long faceted snow ridge along X (NOT a round crater), 1.02-1.13 m high across the middle 90%.
    nx = 15
    xs = [-1.99 + 3.98 * i / nx for i in range(nx + 1)]
    # 7 cross-section stations from south toe (-Y) over undulating crest to north toe (+Y).
    profile = (
        (-0.49, 0.00, 0.00),
        (-0.41, 0.54, 0.04),
        (-0.26, 0.96, 0.06),
        (0.00, 1.07, 0.05),
        (0.26, 0.98, 0.05),
        (0.41, 0.55, 0.04),
        (0.49, 0.00, 0.00),
    )
    top, bot = [], []
    for i, x in enumerate(xs):
        end_edge = i in (0, nx)
        # Keep the middle 92% (|x| <= 1.84) at full cover height >= 1.01 m; slope at outer ends.
        end_k = 0.0 if end_edge else (0.72 if i in (1, nx - 1) else 1.0)
        # Gentle natural undulation along the ridge.
        wave = 0.05 * math.sin(x * 1.7 + 0.4) + 0.03 * math.cos(x * 3.1)
        # Slight carved shovel scoop on the front (-Y) slope near x = 0.25 while keeping back ridge tall.
        scoop = math.exp(-((x - 0.26) / 0.48) ** 2)
        t_row, b_row = [], []
        for j, (y0, z0, jz) in enumerate(profile):
            edge_y = j in (0, len(profile) - 1)
            px = x + (0.0 if end_edge else p.j(0.055))
            py = y0 * (0.35 if end_edge else (0.86 if i in (1, nx - 1) else 1.0))
            if not edge_y and not end_edge:
                py += p.j(0.035)
            z = (z0 + wave * (1.0 if 2 <= j <= 4 else 0.4)) * end_k
            if j == 1:
                z -= 0.16 * scoop
            elif j == 2:
                z -= 0.18 * scoop
            elif j in (3, 4) and not end_edge and i not in (1, nx - 1):
                z = max(z + p.j(jz), 1.02)
            elif not edge_y and not end_edge:
                z = max(0.08, z + p.j(jz))
            if edge_y or end_edge:
                z = 0.0
            t_row.append(Vector((px, py, z)))
            b_row.append(Vector((px * 0.96, py * 0.92, -0.02)))
        top.append(t_row)
        bot.append(b_row)
    grid_slab(p, top, bot, "snow")

    # Faceted displaced snow chunks around the dug spot and toes.
    for cx, cy, z0, rx, ry, h in (
        (0.05, -0.34, 0.0, 0.24, 0.14, 0.26),
        (0.54, -0.35, 0.0, 0.22, 0.13, 0.22),
        (-1.25, -0.36, 0.0, 0.26, 0.12, 0.19),
        (1.32, 0.36, 0.0, 0.28, 0.12, 0.18),
        (-0.55, 0.37, 0.0, 0.24, 0.11, 0.16),
        (0.68, -0.20, 0.62, 0.12, 0.10, 0.11),
        (-0.18, -0.18, 0.72, 0.10, 0.09, 0.09),
    ):
        p.rock((cx, cy, z0), rx, ry, h, "snow", n=6)

    # Chunky shovel stuck into the front-center scoop, blade half-exposed like kar_yigini.jpg.
    shov_m = (
        Matrix.Translation((0.24, -0.20, 0.68))
        @ Matrix.Rotation(math.radians(-14), 4, "Z")
        @ Matrix.Rotation(math.radians(-19), 4, "Y")
        @ Matrix.Rotation(math.radians(6), 4, "X")
    )
    # Curved scooped metal blade with raised side edges and central rib.
    sx_cols = (-0.145, -0.095, 0.0, 0.095, 0.145)
    sz_rows = (0.0, 0.08, 0.23, 0.34)
    blade_f, blade_b = [], []
    for r, sz in enumerate(sz_rows):
        w_scale = (0.76, 0.96, 1.0, 0.98)[r]
        frow, brow = [], []
        for c, sx in enumerate(sx_cols):
            x = sx * w_scale
            # Side lips curl forward (-Y), center has a subtle spine rib.
            rim_curl = -0.032 if c in (0, 4) else (-0.008 if c == 2 else 0.004)
            tip_taper = 0.006 if r == 0 else 0.018
            frow.append(shov_m @ Vector((x, rim_curl, sz)))
            brow.append(shov_m @ Vector((x * 0.96, rim_curl + tip_taper, sz)))
        blade_f.append(frow)
        blade_b.append(brow)
    grid_slab(p, blade_f, blade_b, "stone_dark")

    # Metal socket collar & transition neck.
    p.cone(shov_m @ Vector((0, 0.002, 0.30)), shov_m @ Vector((0, 0.002, 0.49)), 0.042, 0.031, 6, "metal")
    p.cone(shov_m @ Vector((0, 0.002, 0.31)), shov_m @ Vector((0, -0.002, 0.17)), 0.026, 0.010, 5, "metal")

    # Chunky flared wooden handle (octagonal/squared cross-section like the concept).
    handle_rings = []
    for sz, rx, ry in ((0.46, 0.028, 0.025), (0.68, 0.031, 0.028), (0.94, 0.037, 0.032), (0.97, 0.031, 0.027)):
        ring = []
        for i in range(6):
            a = math.tau * i / 6 + math.pi / 6
            ring.append(shov_m @ Vector((rx * math.cos(a), 0.002 + ry * math.sin(a), sz)))
        handle_rings.append(ring)
    loft_rings(p, handle_rings, "timber", tri_mode="quad")


# --- 40 ucurum (8x2, ~4 m tall rock cliff wall, NO village on top) --------

def ucurum(p):
    # Solid dark rock core guarantees 100% solidity front & side.
    p.box((-3.86, 3.86), (-0.64, 0.64), (0.0, 3.82), "stone_dark", 0.0, 0.0)

    def cliff_pillar(x0, x1, y_near, y_far, h, mat, batter=0.14):
        """Sheer faceted vertical rock column with diagonal shear faces."""
        levels = (0.0, 0.28, 0.56, 0.82, 1.0)
        rings = []
        cx = (x0 + x1) * 0.5
        hx = (x1 - x0) * 0.5
        sign = -1 if y_near < y_far else 1
        for k, t in enumerate(levels):
            z = h * t + (p.j(0.14) if 0 < k < len(levels) - 1 else 0.0)
            out_y = y_near - sign * batter * t
            in_y = y_far
            # Slightly irregular 6-point cross-section (flat back, jagged faceted front face).
            shrink = 1.0 - 0.05 * t
            mid_out = out_y + sign * (0.08 * (1.0 - 0.4 * t) + p.j(0.05))
            pts = [
                (cx - hx * shrink, in_y, z),
                (cx + hx * shrink, in_y, z),
                (cx + hx * shrink * (0.96 + p.j(0.05)), out_y + p.j(0.04), z),
                (cx + hx * 0.28 + p.j(0.08), mid_out, z),
                (cx - hx * 0.28 + p.j(0.08), mid_out + p.j(0.04), z),
                (cx - hx * shrink * (0.96 + p.j(0.05)), out_y + p.j(0.04), z),
            ]
            if sign < 0:
                pts = list(reversed(pts))
            rings.append([Vector(pt) for pt in pts])
        loft_rings(p, rings, mat, tri_mode="alt")

    # 8 interlocking sheer vertical cliff columns along front (-Y) and 7 along back (+Y).
    front_cuts = (-3.98, -2.95, -1.96, -0.92, 0.08, 1.12, 2.08, 3.04, 3.98)
    for i, (a, b) in enumerate(zip(front_cuts, front_cuts[1:])):
        h = 3.86 + p.r.uniform(-0.08, 0.16)
        mat = "stone_dark" if i in (1, 4, 6) else "stone"
        cliff_pillar(a + 0.015, b - 0.015, -0.84 + p.j(0.06), -0.25, h, mat, batter=0.14)

    back_cuts = (-3.98, -2.80, -1.62, -0.46, 0.68, 1.82, 2.92, 3.98)
    for i, (a, b) in enumerate(zip(back_cuts, back_cuts[1:])):
        h = 3.86 + p.r.uniform(-0.08, 0.14)
        mat = "stone_dark" if i in (0, 3, 5) else "stone"
        cliff_pillar(a + 0.015, b - 0.015, 0.84 + p.j(0.06), 0.25, h, mat, batter=0.14)

    # End crag caps closing the east and west cliff flanks cleanly.
    for sx in (-1, 1):
        p.rock((sx * 3.72, 0.0, 0.0), 0.30, 0.86, 3.85, "stone", n=6,
               levels=((0, 1.0), (0.35, 0.96), (0.72, 0.90), (1.0, 0.78)))

    # Stepped lower buttress ledges along the base (signature feature of ucurum.jpg).
    front_buttresses = (
        (-3.42, -0.74, 0.52, 0.24, 1.35, "stone", True),
        (-2.45, -0.73, 0.54, 0.25, 1.82, "stone_dark", False),
        (-1.42, -0.75, 0.52, 0.23, 1.15, "stone", True),
        (-0.36, -0.74, 0.56, 0.24, 1.60, "stone", False),
        (0.76, -0.74, 0.54, 0.25, 2.05, "stone_dark", True),
        (1.88, -0.74, 0.54, 0.24, 1.48, "stone", False),
        (3.10, -0.73, 0.72, 0.25, 1.18, "stone", True),
    )
    for cx, cy, rx, ry, h, mat, has_snow in front_buttresses:
        p.rock((cx, cy, 0.0), rx, ry, h, mat, n=6,
               levels=((0, 1.0), (0.55, 0.94), (0.88, 0.80), (1.0, 0.62)))
        if has_snow:
            p.mound(kp.flat(h * 0.96), cx, cy + 0.04, rx * 0.58, ry * 0.62, 0.16, n=7)

    back_buttresses = (
        (-3.15, 0.74, 0.64, 0.24, 1.25, "stone", True),
        (-1.55, 0.74, 0.66, 0.24, 1.70, "stone_dark", False),
        (0.15, 0.74, 0.70, 0.24, 1.40, "stone", True),
        (1.90, 0.74, 0.64, 0.24, 1.85, "stone", False),
        (3.25, 0.74, 0.56, 0.23, 1.10, "stone_dark", True),
    )
    for cx, cy, rx, ry, h, mat, has_snow in back_buttresses:
        p.rock((cx, cy, 0.0), rx, ry, h, mat, n=6,
               levels=((0, 1.0), (0.55, 0.94), (0.88, 0.80), (1.0, 0.62)))
        if has_snow:
            p.mound(kp.flat(h * 0.96), cx, cy - 0.04, rx * 0.56, ry * 0.60, 0.15, n=7)

    # Thick natural snow blanket on top of the cliff (NO village, NO road, NO tiny huts).
    def cliff_top(u, v, h):
        undul = 0.09 * math.sin(u * 0.9) + 0.06 * math.cos(u * 1.9 + v * 1.4)
        return Vector((u, v, 3.92 + undul + h))

    p.snow(cliff_top, (-3.88, 3.88), (-0.74, 0.74), 0.28, step=0.62, lip=0.07, drip=0.22, ragged=0.07)
    # Extra chunky drifts on top for silhouette variation.
    for cx, cy, rx, ry, h in (
        (-2.5, 0.05, 1.1, 0.48, 0.22),
        (0.4, -0.05, 1.35, 0.52, 0.26),
        (2.8, 0.08, 0.95, 0.45, 0.20),
    ):
        p.mound(kp.flat(4.10), cx, cy, rx, ry, h, n=8)

    # A few chunky icicles along the upper overhanging snow edge (all well above 2.2 m).
    for x, y, length in (
        (-3.2, -0.82, 0.34), (-1.5, -0.83, 0.26), (0.4, -0.82, 0.38),
        (2.3, -0.81, 0.28), (-2.1, 0.82, 0.30), (1.4, 0.82, 0.32),
    ):
        p.icicle((x, y, 3.86), length, r=0.032)

    # Small ground snow drifts tucked at the foot.
    for cx, cy, rx, ry, h in (
        (-2.9, -0.85, 0.52, 0.13, 0.14), (-0.8, -0.85, 0.58, 0.13, 0.16),
        (1.4, -0.85, 0.54, 0.13, 0.14), (2.6, 0.85, 0.60, 0.13, 0.15),
        (-1.2, 0.85, 0.64, 0.13, 0.15),
    ):
        p.mound(kp.flat(0.0), cx, cy, rx, ry, h, n=7)


# --- 41 cam_korusu (4x4, five pines only, NO huts) ------------------------

def _pine(p, cx, cy, height, radius, tiers, lean_x=0.0, lean_y=0.0):
    """Stylized faceted snow-laden pine (lean tri count so 5 fit well under 6k)."""
    def axis(z):
        t = z / height
        return Vector((cx + lean_x * t * t, cy + lean_y * t * t, z))

    # Flared dark-bark trunk with alternating root buttresses at ground level.
    n_t = 8
    t_rings = []
    for z_frac, r_val, flared in (
        (0.0, radius * 0.26, True),
        (0.05, radius * 0.19, True),
        (0.14, radius * 0.14, False),
        (0.42, radius * 0.11, False),
        (0.84, radius * 0.04, False),
    ):
        c = axis(height * z_frac)
        ring = []
        for i in range(n_t):
            a = math.tau * i / n_t
            k = (1.22 if i % 2 == 0 else 0.78) if flared else p.r.uniform(0.94, 1.06)
            ring.append(c + Vector((r_val * k * math.cos(a), r_val * k * math.sin(a), 0.0)))
        t_rings.append(ring)
    loft_rings(p, t_rings, "timber_dark", tri_mode="quad")

    # Tiered folded-frond leaf skirts + heavy faceted snow mantles.
    spin = p.r.random() * math.tau
    z_low = height * 0.15
    z_hi = height * 0.76
    for ti in range(tiers):
        frac = ti / max(1, tiers - 1)
        spin += 0.55
        fronds = 6 if frac < 0.55 else 5
        m = fronds * 2
        tier_r = radius * (1.0 - 0.52 * frac)
        z_hem = z_low + (z_hi - z_low) * frac
        rise = height * (0.24 - 0.04 * frac)
        z_neck = z_hem + rise
        c_neck = axis(z_neck)
        c_mid = axis(z_hem + rise * 0.50)
        c_hem = axis(z_hem)

        # Leaf tier (3 rings + recessed bottom apex for solid faceted umbrella).
        r0, r1, r2 = [], [], []
        angles = [spin + math.tau * (i + p.j(0.06)) / m for i in range(m)]
        tips_scale = [p.r.uniform(0.93, 1.02) if i % 2 == 0 else p.r.uniform(0.60, 0.70) for i in range(m)]
        for i, (a, ts) in enumerate(zip(angles, tips_scale)):
            ca, sa = math.cos(a), math.sin(a)
            is_ridge = (i % 2 == 0)
            r0.append(c_neck + Vector((max(0.06, tier_r * 0.16) * ca, max(0.06, tier_r * 0.16) * sa, 0.0)))
            mid_r = tier_r * (0.62 if is_ridge else 0.44)
            mid_z = 0.05 if is_ridge else -0.02
            r1.append(c_mid + Vector((mid_r * ca, mid_r * sa, mid_z)))
            hem_z = (-0.07 if is_ridge else 0.10) + p.j(0.03)
            r2.append(c_hem + Vector((tier_r * ts * ca, tier_r * ts * sa, hem_z)))
        loft_rings(p, [r2, r1, r0], "leaf", bot_apex=c_hem + Vector((0, 0, 0.14)), tri_mode="alt")

        # Snow mantle clinging over the upper surface of the bough tier.
        snow_reach = 0.86 if frac >= 0.45 else 0.70
        s0, s1, s2 = [], [], []
        for i, (a, ts) in enumerate(zip(angles, tips_scale)):
            ca, sa = math.cos(a), math.sin(a)
            is_ridge = (i % 2 == 0)
            s_reach = snow_reach * (p.r.uniform(0.88, 1.04) if is_ridge else p.r.uniform(0.70, 0.84))
            rad = tier_r * ts * s_reach
            z_on = z_neck - rise * (rad / max(tier_r * ts, 0.05)) ** 1.15
            # Top snow ring near trunk, outer drooping snow lip, tucked inner underside.
            s0.append(c_neck + Vector((max(0.05, tier_r * 0.15) * ca, max(0.05, tier_r * 0.15) * sa, 0.08)))
            s1.append(Vector((c_hem.x + rad * ca, c_hem.y + rad * sa, z_on + (0.09 if is_ridge else 0.05))))
            s2.append(Vector((c_hem.x + rad * 0.94 * ca, c_hem.y + rad * 0.94 * sa,
                              z_on - (0.04 if is_ridge else 0.01))))
        loft_rings(p, [s2, s1, s0], "snow", bot_apex=c_mid + Vector((0, 0, 0.02)), tri_mode="alt")

    # Peaked toothed crown: leaf under-cone + thick bright white snow cone (signature of cam_korusu.jpg).
    for r_k, z0_f, z1_f, mat, drop in (
        (0.37, 0.77, 0.97, "leaf", 0.11),
        (0.35, 0.80, 1.02, "snow", 0.14),
    ):
        m = 10
        r_cr = radius * r_k
        c0 = axis(height * z0_f)
        c1 = axis(height * (z0_f + z1_f) * 0.5)
        c_top = axis(height * z1_f)
        hem_ring, mid_ring = [], []
        for i in range(m):
            a = spin + math.tau * i / m
            is_tip = (i % 2 == 0)
            k = 1.06 if is_tip else 0.80
            hem_ring.append(c0 + Vector((r_cr * k * math.cos(a), r_cr * k * math.sin(a),
                                         -drop if is_tip else 0.04)))
            mid_ring.append(c1 + Vector((r_cr * 0.50 * math.cos(a), r_cr * 0.50 * math.sin(a), 0.0)))
        loft_rings(p, [hem_ring, mid_ring], mat,
                   bot_apex=c0 + Vector((0, 0, 0.08)), top_apex=c_top, tri_mode="alt")


def cam_korusu(p):
    # Five pines ONLY (NO huts!), arranged naturally inside 4x4 with all lower boughs inside [-2, 2].
    trees = (
        (0.06, 0.28, 5.25, 1.14, 5, 0.04, 0.03),     # central-back hero pine
        (-1.02, -0.56, 4.35, 0.92, 4, -0.06, -0.04),  # front-left pine
        (1.00, -0.66, 4.05, 0.90, 4, 0.05, -0.05),    # front-right pine
        (-1.05, 0.98, 3.80, 0.86, 4, -0.05, 0.05),    # back-left pine
        (1.04, 0.90, 4.60, 0.88, 4, 0.06, 0.04),      # back-right pine
    )
    for cx, cy, h, r, tiers, lx, ly in trees:
        _pine(p, cx, cy, h, r, tiers, lx, ly)

    # Organic snowy ground drifts around the five trunks (no stone plinth border).
    for cx, cy, rx, ry, h in (
        (0.05, 0.20, 1.28, 1.15, 0.22),
        (-1.02, -0.54, 0.84, 0.82, 0.20),
        (1.00, -0.64, 0.84, 0.80, 0.19),
        (-1.04, 0.96, 0.82, 0.80, 0.18),
        (1.02, 0.88, 0.84, 0.80, 0.20),
        (0.00, -1.15, 0.92, 0.52, 0.14),
    ):
        p.mound(kp.flat(0.0), cx, cy, rx, ry, h, n=9)

    # A few small boulders and winter grass tufts tucked around the forest floor.
    for cx, cy, rx, ry, h, mat in (
        (-0.32, -1.18, 0.24, 0.20, 0.24, "stone"),
        (0.45, -1.26, 0.18, 0.16, 0.17, "stone_dark"),
        (-1.55, 0.18, 0.22, 0.19, 0.20, "stone"),
        (1.52, 0.12, 0.20, 0.18, 0.18, "stone_dark"),
    ):
        p.rock((cx, cy, 0.0), rx, ry, h, mat, n=6)
    for gx, gy in ((-0.58, -1.28), (0.20, -1.35), (1.35, -1.22), (-1.40, -1.15)):
        grass_tuft(p, gx, gy, 0.05, blades=4, h=0.24)


# --- 42 ev_arkasi (10x3, closed back wall of two village houses) ----------

def _lean_window(m, s, a, z=1.02, w=1.06, h=0.92, bev=0.025):
    """Low-tri recessed paned timber window matching kaplica_buildings style."""
    s.box(m, (a - w / 2, a + w / 2), (z, z + h), (-0.11, -0.20), "stone_dark", 0)
    for x in (a - w / 2, a + w / 2):
        s.box(m, (x - 0.075, x + 0.075), (z, z + h), (-0.01, -0.18), "timber", 0)
    s.box(m, (a - 0.032, a + 0.032), (z, z + h), (-0.06, -0.13), "timber_dark", 0)
    s.box(m, (a - w / 2, a + w / 2), (z + h / 2 - 0.028, z + h / 2 + 0.028), (-0.06, -0.13), "timber_dark", 0)
    s.box(m, (a - w / 2 - 0.18, a + w / 2 + 0.18), (z + h, z + h + 0.16), (0.0, -0.18), "timber", bev)
    s.box(m, (a - w / 2 - 0.14, a + w / 2 + 0.14), (z - 0.15, z), (0.0, -0.18), "timber", bev)
    kb.drift(m, s, a - w / 2 - 0.08, a + w / 2 + 0.08, z, 0.11, 0.11)


def ev_arkasi(p):
    # Closed twin-house rear block (not enterable), reusing kaplica_buildings helpers.
    kb.rnd.seed("ev_arkasi")
    m = kb.Mesh()
    W, D, H = 10.0, 3.0, 2.50
    foot = 0.36

    # Solid dark interior core (guarantees 100% solid cover).
    kb.box(m, (-W / 2 + 0.16, -D / 2 + 0.16, 0.0), (W / 2 - 0.16, D / 2 - 0.16, H), "timber_dark", 0)

    sides = {name: kb.Side(name, W, D) for name in "NESW"}

    # Continuous chunky stone foundation plinth around all 4 sides.
    plinth_widths = {
        "S": (1.28, 1.22, 1.26, 1.24, 1.24, 1.26, 1.22, 1.28),
        "N": (2.05, 1.95, 2.00, 1.95, 2.05),
    }
    for name in "SN":
        s = sides[name]
        x = -W / 2
        for w in plinth_widths[name]:
            mat = "stone_dark" if kb.rnd.random() < 0.25 else "stone"
            s.box(m, (x, x + w - 0.018), (0.0, foot + kb.r(-0.02, 0.02)), (0.0, -0.28), mat, 0.035, 0.01)
            x += w
        if name == "S":
            for a0, a1 in ((-4.65, -2.75), (-1.15, 1.15), (2.75, 4.65)):
                kb.drift(m, s, a0, a1, 0.0, 0.21, 0.16)
        else:
            for a0, a1 in ((-4.20, -1.40), (1.40, 4.20)):
                kb.drift(m, s, a0, a1, 0.0, 0.19, 0.16)
    for name in "EW":
        s = sides[name]
        y = -D / 2 + 0.28
        for w in (1.23, 1.21):
            mat = "stone_dark" if kb.rnd.random() < 0.25 else "stone"
            s.box(m, (y, y + w - 0.018), (0.0, foot + kb.r(-0.02, 0.02)), (0.0, -0.28), mat, 0.035, 0.01)
            y += w
        kb.drift(m, s, -0.95, 0.95, 0.0, 0.19, 0.16)

    # Timber siding, horizontal rails, posts, diagonal braces and windows on front/back (S/N).
    for name in "SN":
        s = sides[name]
        kb.planks(m, kb.rect(-4.84, 4.84, foot, H - 0.04), s.on(-0.18), s.n, 0.72, 0.045)
        # Sill rail and top wall plate.
        s.box(m, (-4.92, 4.92), (foot - 0.02, foot + 0.14), (-0.04, -0.24), "timber", 0)
        s.box(m, (-4.92, 4.92), (H - 0.18, H), (-0.04, -0.26), "timber", 0)
        # Vertical posts at corners, house junction (0), and house midpoints.
        for a in (-4.86, -2.50, 0.0, 2.50, 4.86):
            hw = 0.14 if abs(a) > 4.5 or a == 0.0 else 0.11
            s.box(m, (a - hw, a + hw), (foot, H), (-0.02, -0.26), "timber", 0.025)
        # Diagonal lower timber braces (echoing ev_arkasi.jpg).
        for a0, a1 in ((-4.74, -2.62), (-2.38, -0.14), (0.14, 2.38), (2.62, 4.74)):
            kb.beam(m, s.p(a0, foot + 0.12, -0.11), s.p(a1, 0.96, -0.11), 0.08, 0.12, "timber", 0)
        # Recessed paned windows.
        win_xs = (-3.68, -1.30, 1.30, 3.68) if name == "S" else (-3.65, 3.65)
        for wx in win_xs:
            _lean_window(m, s, wx, z=1.04, w=1.02, h=0.90, bev=0.025 if name == "S" else 0)

    # Timber siding, braces and centered windows on east/west ends.
    for name in "EW":
        s = sides[name]
        kb.planks(m, kb.rect(-1.32, 1.32, foot, H - 0.04), s.on(-0.18), s.n, 0.66, 0.045)
        s.box(m, (-1.36, 1.36), (foot - 0.02, foot + 0.14), (-0.04, -0.24), "timber", 0)
        s.box(m, (-1.36, 1.36), (H - 0.18, H), (-0.04, -0.26), "timber", 0)
        kb.beam(m, s.p(-1.26, foot + 0.12, -0.11), s.p(0.0, 0.96, -0.11), 0.08, 0.12, "timber", 0)
        kb.beam(m, s.p(1.26, foot + 0.12, -0.11), s.p(0.0, 0.96, -0.11), 0.08, 0.12, "timber", 0)
        _lean_window(m, s, 0.0, z=1.04, w=0.96, h=0.88, bev=0)

    # Twin gable roofs side-by-side (left ridge x=-2.5 tan=0.62, right ridge x=+2.5 tan=0.56,
    # both meeting cleanly at the shared valley x=0, z=2.80). Overhangs stay strictly >= 2.26 m.
    y0, y1 = -1.86, 1.86
    x_profile = (
        (-5.32, 2.60),
        (-3.91, 3.48),
        (-2.50, 4.35),
        (-1.25, 3.58),
        (0.00, 2.80),
        (1.25, 3.50),
        (2.50, 4.20),
        (3.91, 3.41),
        (5.32, 2.62),
    )
    ys = [y0 + (y1 - y0) * i / 4 for i in range(5)]

    # Roof deck underneath the snow.
    deck_top = [[kb.V(x, y, z) for x, z in x_profile] for y in (y0, y1)]
    deck_bot = [[pt - kb.Z * 0.14 for pt in row] for row in deck_top]
    kb.sheet(m, deck_top, deck_bot, "roof")

    # Continuous thick faceted snow blanket spanning both roofs and the central valley.
    snow_top, snow_bot = [], []
    for iy, y in enumerate(ys):
        rim_y = iy in (0, len(ys) - 1)
        t_row, b_row = [], []
        for ix, (x, z) in enumerate(x_profile):
            rim_x = ix in (0, len(x_profile) - 1)
            ridge = ix in (2, 6)
            valley = ix == 4
            thick = 0.24 if (rim_x or rim_y) else (0.36 if valley else (0.32 if ridge else kb.r(0.24, 0.42)))
            jx = 0.0 if (rim_x or ridge or valley) else kb.r(-0.18, 0.18)
            jy = 0.0 if rim_y else kb.r(-0.18, 0.18)
            t_row.append(kb.V(x + jx, y + jy, z + thick))
            b_row.append(kb.V(x, y, z - 0.03))
        snow_top.append(t_row)
        snow_bot.append(b_row)
    kb.sheet(m, snow_top, snow_bot, "snow")

    # Soft overhanging snow lips along the outer eaves and front/back twin-gable verges.
    eave_l = [row[0] for row in snow_top]
    kb.lip(m, eave_l, [kb.V(-1, 0, 0)] * len(eave_l), 0.22,
           drop=0.16, drip=0.18, step=0.68, icicles=0.45, zmin=2.26)
    eave_r = list(reversed([row[-1] for row in snow_top]))
    kb.lip(m, eave_r, [kb.V(1, 0, 0)] * len(eave_r), 0.22,
           drop=0.16, drip=0.18, step=0.68, icicles=0.45, zmin=2.26)
    kb.lip(m, snow_top[0], [kb.V(0, -1, 0)] * len(x_profile), 0.20,
           drop=0.14, drip=0.14, step=0.82, icicles=0.0, zmin=2.28)
    kb.lip(m, list(reversed(snow_top[-1])), [kb.V(0, 1, 0)] * len(x_profile), 0.20,
           drop=0.14, drip=0.14, step=0.82, icicles=0.0, zmin=2.28)

    # Planked gable triangles, king posts, and heavy rake fascia beams meeting cleanly at the valley.
    gables = (
        (-2.50, 4.35, 0.62, -1),
        (2.50, 4.20, 0.56, 1),
    )
    for cx, zr, tan, out_sg in gables:
        def T(s, t, z, cx=cx):
            return kb.V(cx + s, t, z)

        z0 = (zr - 0.14) - 0.22 * 0.45
        for sy in (-1, 1):
            kb.gable_front(m, T, 2.42, 2.50, sy * 1.44, sy * 1.84, H, zr, tan,
                           tie=0.22, king=True, plank=0.72, fascia=0.22)
            # Extend only the outer rake fascia beam across the 0.34 m eave overhang.
            y_rake = sy * (1.84 - 0.10)
            kb.beam(m, T(out_sg * 2.46, y_rake, z0 - tan * 2.46),
                    T(out_sg * 2.86, y_rake, z0 - tan * 2.86), 0.18, 0.22, "timber", 0)
            # Projecting ridge beam tail.
            kb.beam(m, T(0, sy * 1.30, zr - 0.36), T(0, sy * 1.92, zr - 0.36), 0.24, 0.24, "timber_dark", 0)

    # Eave rafter tails on east/west outer eaves.
    for sx, ez in ((-1, 2.60), (1, 2.62)):
        for y in (-1.35, -0.45, 0.45, 1.35):
            kb.beam(m, kb.V(sx * 4.82, y, ez + 0.16), kb.V(sx * 5.26, y, ez - 0.08),
                    0.14, 0.14, "timber_dark", 0)

    # Chunky stone chimney rising from the central roof valley (signature detail of ev_arkasi.jpg).
    ch_x, ch_y = 0.04, -0.32
    kb.box(m, (ch_x - 0.42, ch_y - 0.42, 2.75), (ch_x + 0.42, ch_y + 0.42, 3.65), "stone", 0.04, 0.015)
    kb.box(m, (ch_x - 0.38, ch_y - 0.38, 3.63), (ch_x + 0.38, ch_y + 0.38, 4.25), "stone_dark", 0.04, 0.015)
    kb.box(m, (ch_x - 0.46, ch_y - 0.46, 4.23), (ch_x + 0.46, ch_y + 0.46, 4.42), "stone", 0.035, 0.01)
    kb.box(m, (ch_x - 0.26, ch_y - 0.26, 4.36), (ch_x + 0.26, ch_y + 0.26, 4.44), "stone_dark", 0)
    kb.snow_cap(m, ch_x - 0.42, ch_x + 0.42, ch_y - 0.42, ch_y + 0.42, 4.41,
                th=0.14, drop=0.09, drip=0.08, cell=0.45)

    merge_kb(p, m)


# --- 43 sandik (1x1, closed wooden crate) ---------------------------------

def sandik(p):
    # Closed wooden crate (NOT an open water tub), faithful to sandik.jpg's chunky framing.
    half = 0.43
    top_z = 0.78

    # Solid inner dark timber core.
    p.box((-half + 0.04, half - 0.04), (-half + 0.04, half - 0.04), (0.01, top_z - 0.03), "timber_dark", 0, 0)

    # Four chunky corner posts with metal rivets.
    for sx in (-1, 1):
        for sy in (-1, 1):
            cx, cy = sx * (half - 0.07), sy * (half - 0.07)
            p.box((cx - 0.07, cx + 0.07), (cy - 0.07, cy + 0.07), (0.0, top_z), "timber", 0.016, 0.004)
            for z in (0.10, top_z - 0.10):
                p.cone((cx, cy + sy * 0.065, z), (cx, cy + sy * 0.082, z), 0.014, 0.010, 6, "metal")
                p.cone((cx + sx * 0.065, cy, z), (cx + sx * 0.082, cy, z), 0.014, 0.010, 6, "metal")

    # Perimeter bottom & top frame rails and recessed side planks with diagonal braces on all 4 faces.
    for rot in range(4):
        rot_m = Matrix.Rotation(math.pi / 2 * rot, 3, "Z")
        spin = lambda x, y, z, rm=rot_m: rm @ Vector((x, y, z))  # noqa: E731
        # Bottom and top rails.
        p.box((-0.30, 0.30), (-half + 0.01, -half + 0.085), (0.01, 0.13), "timber", 0.012, 0.003, f=spin)
        p.box((-0.30, 0.30), (-half + 0.01, -half + 0.085), (top_z - 0.12, top_z), "timber", 0.012, 0.003, f=spin)
        # 3 horizontal recessed planks.
        for z0, z1 in ((0.13, 0.305), (0.31, 0.485), (0.49, 0.66)):
            p.box((-0.30, 0.30), (-half + 0.035, -half + 0.08), (z0, z1), "timber", 0.008, 0.003, f=spin)
        # Bold diagonal brace across the panel (matching sandik.jpg).
        p0 = spin(-0.27, -half + 0.032, 0.14)
        p1 = spin(0.27, -half + 0.032, 0.65)
        p.sweep([p0, p1], 0.055, 0.105, "timber", 0.010, 0.002)

    # Closed planked top lid with two cross-battens and a front metal latch.
    for i in range(4):
        y0 = -0.36 + i * 0.18
        p.box((-0.39, 0.39), (y0 + 0.006, y0 + 0.174), (top_z - 0.04, top_z + 0.015), "timber", 0.010, 0.003)
    for bx in (-0.25, 0.25):
        p.box((bx - 0.055, bx + 0.055), (-0.41, 0.41), (top_z + 0.005, top_z + 0.052), "timber_dark", 0.010, 0.002)
        for by in (-0.32, 0.32):
            p.cone((bx, by, top_z + 0.048), (bx, by, top_z + 0.064), 0.014, 0.010, 6, "metal")
    # Small metal clasp on the front (-Y) edge.
    p.box((-0.055, 0.055), (-half - 0.01, -half + 0.03), (top_z - 0.11, top_z + 0.025), "metal", 0.006, 0.0)

    # Chunky snow patches perched on the closed lid, corners, and small icicle drips.
    p.snow(kp.flat(top_z + 0.015), (-0.41, 0.16), (-0.10, 0.41), 0.085,
           step=0.18, lip=0.028, drip=0.09, ragged=0.035)
    p.snow(kp.flat(top_z + 0.012), (0.14, 0.41), (-0.41, -0.06), 0.070,
           step=0.16, lip=0.024, drip=0.08, ragged=0.03)
    p.mound(kp.flat(top_z + 0.012), -0.34, -0.34, 0.11, 0.11, 0.065, n=7)
    p.icicle((-0.32, 0.43, top_z - 0.02), 0.11, r=0.016)
    p.icicle((0.35, -0.43, top_z - 0.02), 0.09, r=0.015)

    # Ground snow drifts tucked at the crate base.
    p.mound(kp.flat(0.0), -0.18, -0.43, 0.24, 0.07, 0.07, n=7)
    p.mound(kp.flat(0.0), 0.42, 0.12, 0.07, 0.22, 0.065, n=7)


# --- 44 kova (1x1, pair of wooden sauna buckets with ladles and snow) -----

def _sauna_bucket(p, cx, cy, r_bot, r_top, height, ladle_yaw, ladle_lean):
    """Stave-built wooden bucket with metal hoops, snow fill, and wooden ladle."""
    # Inner dark wooden liner and bottom base (prevents gaps between beveled staves).
    n_staves = 11
    m_base = Matrix.Translation((cx, cy, 0.0))
    thick = 0.028
    p.lathe([
        (r_bot - thick, 0.008),
        (r_top - thick, height - 0.006),
        (r_top - thick - 0.016, height - 0.006),
        (r_bot - thick - 0.016, 0.045),
        (0.01, 0.045),
        (0.01, 0.008),
    ], n_staves, "timber_dark", m_base)

    # Individual vertical beveled wooden staves around the perimeter.
    for i in range(n_staves):
        a0 = math.tau * (i + 0.05) / n_staves
        a1 = math.tau * (i + 0.95) / n_staves
        am = 0.5 * (a0 + a1)
        dz = p.j(0.008)
        r_b_in, r_b_out = r_bot - thick * 0.9, r_bot
        r_t_in, r_t_out = r_top - thick * 0.9, r_top
        corners = [
            Vector((cx + r_b_in * math.cos(a0), cy + r_b_in * math.sin(a0), 0.0)),
            Vector((cx + r_b_out * math.cos(a0), cy + r_b_out * math.sin(a0), 0.0)),
            Vector((cx + r_b_out * math.cos(a1), cy + r_b_out * math.sin(a1), 0.0)),
            Vector((cx + r_b_in * math.cos(a1), cy + r_b_in * math.sin(a1), 0.0)),
            Vector((cx + r_t_in * math.cos(a0), cy + r_t_in * math.sin(a0), height + dz)),
            Vector((cx + r_t_out * math.cos(a0), cy + r_t_out * math.sin(a0), height + dz)),
            Vector((cx + r_t_out * math.cos(a1), cy + r_t_out * math.sin(a1), height + dz)),
            Vector((cx + r_t_in * math.cos(a1), cy + r_t_in * math.sin(a1), height + dz)),
        ]
        p.hexa(corners, "timber", bevel=0.005)
        # Occasional snow lip clinging to the wooden rim (like kova.jpg).
        if i % 3 == 1:
            p.mound(kp.flat(height - 0.005), cx + (r_top - 0.015) * math.cos(am),
                    cy + (r_top - 0.015) * math.sin(am), 0.048, 0.042, 0.045, n=6)

    # Two dark metal hoops wrapping the tapered staves + rivet bump.
    for z_f in (0.20, 0.72):
        z0 = height * z_f
        z1 = z0 + 0.034
        r0 = r_bot + (r_top - r_bot) * z_f
        r1 = r_bot + (r_top - r_bot) * (z1 / height)
        p.lathe([
            (r0 - 0.006, z0), (r0 + 0.009, z0),
            (r1 + 0.009, z1), (r1 - 0.006, z1),
        ], n_staves, "metal", m_base)
    # Metal rivet on front of upper hoop.
    ra = -math.pi * 0.45
    rh = r_bot + (r_top - r_bot) * 0.76
    p.cone((cx + rh * math.cos(ra), cy + rh * math.sin(ra), height * 0.76),
           (cx + (rh + 0.018) * math.cos(ra), cy + (rh + 0.018) * math.sin(ra), height * 0.76),
           0.012, 0.008, 6, "metal")

    # Lumpy snow filled inside the bucket.
    p.mound(kp.flat(height * 0.56), cx, cy, r_top - 0.032, r_top - 0.032, height * 0.34, n=9)

    # Chunky wooden sauna ladle resting inside the bucket, handle sticking out diagonally.
    lad_m = (
        Matrix.Translation((cx, cy, height * 0.68))
        @ Matrix.Rotation(ladle_yaw, 4, "Z")
        @ Matrix.Rotation(ladle_lean, 4, "Y")
    )
    # Ladle scoop bowl (thick faceted cup) + small scoop of snow inside.
    p.lathe([
        (0.010, -0.048), (0.055, -0.042), (0.080, 0.0), (0.082, 0.035),
        (0.066, 0.035), (0.060, -0.012), (0.010, -0.025),
    ], 9, "timber", lad_m)
    p.mound(lambda u, v, h: lad_m @ Vector((u, v, -0.008 + h)), 0.0, 0.0, 0.058, 0.058, 0.048, n=7)

    # Tapered flat wooden handle rising out of the scoop.
    h_rings = []
    for t, hx, hy in (
        (0.055, 0.016, 0.020),
        (0.18, 0.018, 0.024),
        (0.38, 0.019, 0.034),
        (0.47, 0.018, 0.038),
        (0.49, 0.012, 0.028),
    ):
        pts = [
            lad_m @ Vector((hx, -hy, t)),
            lad_m @ Vector((-hx, -hy, t)),
            lad_m @ Vector((-hx, hy, t)),
            lad_m @ Vector((hx, hy, t)),
        ]
        h_rings.append(pts)
    loft_rings(p, h_rings, "timber", tri_mode="quad")
    # Dark recessed hanging hole accent near handle tip.
    p.cone(lad_m @ Vector((-0.020, 0.0, 0.43)), lad_m @ Vector((0.020, 0.0, 0.43)), 0.011, 0.011, 6, "timber_dark")


def kova(p):
    # Two chunky wooden sauna buckets side by side, matching kova.jpg inside 1x1 m.
    _sauna_bucket(p, -0.22, -0.05, 0.17, 0.215, 0.41, math.radians(170), math.radians(30))
    _sauna_bucket(p, 0.23, 0.06, 0.155, 0.20, 0.37, math.radians(-18), math.radians(30))
    # Small ground snow drifts tying the pair together.
    p.mound(kp.flat(0.0), 0.0, -0.18, 0.16, 0.10, 0.065, n=7)
    p.mound(kp.flat(0.0), -0.04, 0.22, 0.18, 0.11, 0.07, n=7)


# --- 45 kutuk (1x1, flat chopping stump with axe) -------------------------

def kutuk(p):
    # Flared tree stump with dramatic radiating buttress roots and a FLAT sawn top.
    n = 16  # 8 roots alternating with 8 gullies
    top_z = 0.54
    spin = 0.22
    root_j = [p.r.uniform(0.92, 1.06) for _ in range(n)]
    rings = []
    for z, r_out, r_in in (
        (0.0, 0.47, 0.30),
        (0.11, 0.42, 0.30),
        (0.26, 0.35, 0.30),
        (0.42, 0.33, 0.31),
        (top_z, 0.335, 0.315),
    ):
        ring = []
        for i in range(n):
            a = spin + math.tau * i / n + (0.0 if z == 0 else p.j(0.03))
            rad = (r_out if i % 2 == 0 else r_in) * root_j[i]
            ring.append(Vector((rad * math.cos(a), rad * math.sin(a), z)))
        rings.append(ring)
    loft_rings(p, rings, "timber_dark", tri_mode="alt")

    # Fresh flat sawn wood top disc (lighter timber so the flat top reads crisply).
    top_ring_b = [Vector((pt.x * 0.93, pt.y * 0.93, top_z - 0.02)) for pt in rings[-1]]
    top_ring_t = [Vector((pt.x * 0.91, pt.y * 0.91, top_z + 0.012)) for pt in rings[-1]]
    loft_rings(p, [top_ring_b, top_ring_t], "timber", tri_mode="quad")

    # Subtle radial split cracks on the flat sawn top.
    for a in (0.4, 2.35, 4.45):
        way = Vector((math.cos(a), math.sin(a), 0))
        side = Vector((-way.y, way.x, 0)) * 0.008
        c = Vector((0.0, 0.0, top_z + 0.015))
        tip = c + way * 0.26
        p.hull([c + side, c - side, tip, c - Vector((0, 0, 0.02)), tip - Vector((0, 0, 0.02))], "timber_dark")

    # Chunky woodcutter's axe firmly wedged at an angle into the flat top.
    axe_m = (
        Matrix.Translation((0.02, -0.05, top_z))
        @ Matrix.Rotation(math.radians(-32), 4, "Z")
        @ Matrix.Rotation(math.radians(42), 4, "X")
    )
    # Forged axe head: metal cutting wedge biting into the wood + dark poll block.
    blade_pts = [
        # Sharp buried edge (z = -0.03)
        axe_m @ Vector((-0.005, -0.082, -0.03)),
        axe_m @ Vector((0.005, -0.082, -0.03)),
        axe_m @ Vector((0.005, 0.075, -0.025)),
        axe_m @ Vector((-0.005, 0.075, -0.025)),
        # Thick cheek shoulder (z = 0.095)
        axe_m @ Vector((-0.032, -0.055, 0.095)),
        axe_m @ Vector((0.032, -0.055, 0.095)),
        axe_m @ Vector((0.032, 0.055, 0.095)),
        axe_m @ Vector((-0.032, 0.055, 0.095)),
    ]
    p.hexa(blade_pts, "metal", bevel=0.008)
    # Heavy squared back poll (eye socket where handle passes through along +Y).
    poll_pts = [
        axe_m @ Vector((-0.038, -0.048, 0.088)),
        axe_m @ Vector((0.038, -0.048, 0.088)),
        axe_m @ Vector((0.038, 0.048, 0.088)),
        axe_m @ Vector((-0.038, 0.048, 0.088)),
        axe_m @ Vector((-0.034, -0.040, 0.172)),
        axe_m @ Vector((0.034, -0.040, 0.172)),
        axe_m @ Vector((0.034, 0.040, 0.172)),
        axe_m @ Vector((-0.034, 0.040, 0.172)),
    ]
    p.hexa(poll_pts, "stone_dark", bevel=0.008)

    # Gently curved chunky wooden axe handle running along +Y out of the eye.
    handle_pts = [
        axe_m @ Vector((0.0, -0.055, 0.130)),
        axe_m @ Vector((0.0, 0.14, 0.128)),
        axe_m @ Vector((0.0, 0.34, 0.148)),
        axe_m @ Vector((0.0, 0.47, 0.175)),
    ]
    p.sweep(handle_pts, 0.042, 0.060, "timber", bevel=0.008, jit=0.002)
    # Flared pommel end.
    p.cone(axe_m @ Vector((0.0, 0.44, 0.168)), axe_m @ Vector((0.0, 0.50, 0.184)), 0.032, 0.042, 6, "timber_dark")

    # Snow crescent resting along the back/side rim of the flat top (leaving center & axe clear).
    for ang, r_s, rx, ry, h in (
        (1.65, 0.23, 0.14, 0.10, 0.085),
        (2.45, 0.24, 0.13, 0.10, 0.08),
        (0.85, 0.23, 0.12, 0.09, 0.075),
        (3.35, 0.23, 0.11, 0.09, 0.065),
    ):
        p.mound(kp.flat(top_z + 0.005), r_s * math.cos(ang), r_s * math.sin(ang), rx, ry, h, n=7)

    # Snow drifts tucked into the root gullies + small grass tuft.
    for i in (1, 5, 9, 13):
        a = spin + math.tau * i / n
        p.mound(kp.flat(0.0), 0.36 * math.cos(a), 0.36 * math.sin(a), 0.13, 0.11, 0.095, n=7)
    grass_tuft(p, 0.26, -0.34, 0.0, blades=3, h=0.16)


# --- 46 cuval (1x1, cluster of 4 tied burlap sacks with snow) -------------

def _sack(p, cx, cy, rad, height, lean_x=0.0, lean_y=0.0):
    """Plump tied cloth sack with pinched neck, rope tie, ruffled mouth, and snow fill."""
    n = 12
    spin = p.r.random() * math.tau
    # Profile: (z_frac, r_frac, crinkle_amp)
    levels = (
        (0.00, 0.80, 0.03),
        (0.14, 1.03, 0.05),
        (0.36, 1.00, 0.06),
        (0.58, 0.80, 0.06),
        (0.73, 0.43, 0.04),  # pinched rope neck
        (0.86, 0.62, 0.12),  # flared gathered collar
        (0.98, 0.70, 0.16),  # crinkled outer lip
        (0.95, 0.56, 0.10),  # inner lip thickness
        (0.77, 0.34, 0.04),  # recessed mouth floor
    )
    rings = []
    for k, (zf, rf, crink) in enumerate(levels):
        z = height * zf
        ox = cx + lean_x * zf
        oy = cy + lean_y * zf
        ring = []
        for i in range(n):
            a = spin + math.tau * i / n
            # Alternating pleats at the ruffled collar; softer organic bulges on the belly.
            pleat = (1.0 if i % 2 == 0 else -1.0) if k >= 5 else math.sin(i * 2.3 + spin)
            r_cur = rad * rf * (1.0 + crink * pleat + p.j(0.025))
            dz = (0.024 * (1 if i % 2 == 0 else -1) if k == 6 else 0.0)
            ring.append(Vector((ox + r_cur * math.cos(a), oy + r_cur * math.sin(a), max(0.0, z + dz))))
        rings.append(ring)
    loft_rings(p, rings, "cloth", tri_mode="alt")

    # Dark rope tie wrapping the pinched neck.
    z_tie = height * 0.73
    m_tie = Matrix.Translation((cx + lean_x * 0.73, cy + lean_y * 0.73, z_tie))
    rt = rad * 0.44
    p.lathe([
        (rt - 0.012, -0.018), (rt + 0.018, -0.018),
        (rt + 0.020, 0.018), (rt - 0.012, 0.018),
    ], n, "timber_dark", m_tie)

    # Bright white snow nestled inside the ruffled sack mouth (matching cuval.jpg).
    p.mound(kp.flat(height * 0.80), cx + lean_x * 0.86, cy + lean_y * 0.86,
            rad * 0.54, rad * 0.54, height * 0.18, n=8)


def cuval(p):
    # Diamond cluster of 4 plump tied sacks matching cuval.jpg inside 1x1 m.
    sacks = (
        (0.01, -0.22, 0.225, 0.63, 0.01, -0.03),    # front sack
        (-0.23, 0.03, 0.215, 0.59, -0.03, 0.01),    # left sack
        (0.23, 0.02, 0.215, 0.57, 0.03, 0.01),      # right sack
        (-0.01, 0.22, 0.225, 0.67, -0.01, 0.03),    # back-center tallest sack
    )
    for cx, cy, rad, h, lx, ly in sacks:
        _sack(p, cx, cy, rad, h, lx, ly)
    # Small ground snow puffs nestled between the sacks.
    for cx, cy, rx, ry, h in ((-0.20, -0.22, 0.13, 0.11, 0.07), (0.21, -0.20, 0.13, 0.11, 0.065)):
        p.mound(kp.flat(0.0), cx, cy, rx, ry, h, n=7)


# --- 47 kardan_adam (1x1, chunky faceted snowman with drooping hat) -------

def kardan_adam(p):
    # Subtle snow collar at base so the snowman sits naturally on ground.
    p.mound(kp.flat(0.0), 0.0, 0.0, 0.42, 0.40, 0.09, n=10)

    # Plump faceted lower snowball body (flat bottom at z=0).
    facet_sphere(p, (0.0, 0.0, 0.34), 0.37, 0.35, 0.34, n=10, lat_count=5, mat="snow", jit=0.016, z_floor=0.0)

    # Faceted head snowball nestled on top.
    facet_sphere(p, (0.0, 0.0, 0.84), 0.245, 0.24, 0.235, n=10, lat_count=5, mat="snow", jit=0.010)

    # Coal eyes (stone_dark) on the -Y front face.
    for sx in (-1, 1):
        facet_sphere(p, (sx * 0.092, -0.218, 0.895), 0.034, 0.028, 0.036, n=6, lat_count=3,
                     mat="stone_dark", jit=0.002)

    # Chunky carrot nose (warm timber) projecting forward (-Y) with slight jaunty tilt.
    p.cone((0.0, -0.22, 0.835), (0.018, -0.40, 0.818), 0.040, 0.010, 6, "timber")

    # Coal smile arc + 2 belly buttons.
    for i in range(5):
        t = (i - 2) / 2.0
        sx = t * 0.082
        sz = 0.768 + 0.022 * (t * t)
        r_h = 0.24 * math.sqrt(max(0.05, 1.0 - ((sz - 0.84) / 0.235) ** 2))
        sy = -math.sqrt(max(0.01, r_h * r_h - sx * sx))
        facet_sphere(p, (sx, sy, sz), 0.015, 0.014, 0.015, n=5, lat_count=2, mat="stone_dark", jit=0.0)
    for bz, by in ((0.47, -0.325), (0.32, -0.345)):
        facet_sphere(p, (0.0, by, bz), 0.024, 0.022, 0.024, n=6, lat_count=3, mat="stone_dark", jit=0.002)

    # Cozy wrapped neck scarf + two draped fringed tails on the front-left shoulder (cloth).
    m_neck = Matrix.Translation((0.0, 0.0, 0.64))
    p.lathe([
        (0.18, -0.04), (0.245, -0.045), (0.26, 0.0), (0.245, 0.045), (0.18, 0.04),
    ], 12, "cloth", m_neck)
    for dx, w, len_z in ((-0.16, 0.055, 0.24), (-0.09, 0.046, 0.19)):
        f_grid, b_grid = [], []
        for k, t in enumerate((0.0, 0.45, 1.0)):
            z = 0.63 - len_z * t
            y = -0.22 - 0.13 * t + 0.02 * (k == 1)
            x0 = dx - 0.06 * t
            f_grid.append([Vector((x0 - w, y - 0.025, z)), Vector((x0, y - 0.032, z - (0.03 if k == 2 else 0.0))),
                           Vector((x0 + w, y - 0.025, z))])
            b_grid.append([Vector((x0 - w, y + 0.015, z)), Vector((x0, y + 0.010, z - (0.02 if k == 2 else 0.0))),
                           Vector((x0 + w, y + 0.015, z))])
        grid_slab(p, f_grid, b_grid, "cloth")

    # Iconic drooping winter cap / nightcap (cloth) flopping down to the left (-X), matching kardan_adam.jpg.
    brim_m = Matrix.Translation((0.0, 0.01, 1.00)) @ Matrix.Rotation(math.radians(-10), 4, "X")
    p.lathe([
        (0.20, -0.055), (0.275, -0.045), (0.285, 0.015), (0.265, 0.065), (0.20, 0.055),
    ], 12, "cloth", brim_m)

    # Lofted drooping cap tail curving up from the crown then flopping down to the left (-X).
    cap_stations = (
        (Vector((0.00, 0.02, 1.03)), Vector((0.0, 0.0, 1.0)), 0.245, 0.235),
        (Vector((-0.02, 0.03, 1.19)), Vector((-0.18, 0.0, 0.98)), 0.215, 0.205),
        (Vector((-0.08, 0.03, 1.33)), Vector((-0.55, 0.0, 0.83)), 0.165, 0.155),
        (Vector((-0.20, 0.02, 1.34)), Vector((-0.92, 0.0, -0.38)), 0.125, 0.118),
        (Vector((-0.31, 0.00, 1.18)), Vector((-0.55, 0.0, -0.83)), 0.092, 0.085),
        (Vector((-0.36, -0.02, 1.00)), Vector((-0.28, 0.0, -0.96)), 0.055, 0.050),
    )
    cap_rings = []
    n_cap = 10
    for pos, tang, rx, ry in cap_stations:
        t_dir = tang.normalized()
        side = t_dir.cross(Vector((0, 1, 0)))
        side = (side if side.length > 0.05 else Vector((1, 0, 0))).normalized()
        fwd = side.cross(t_dir).normalized()
        ring = [
            pos + side * (rx * math.cos(math.tau * i / n_cap)) + fwd * (ry * math.sin(math.tau * i / n_cap))
            for i in range(n_cap)
        ]
        cap_rings.append(ring)
    loft_rings(p, cap_rings, "cloth", top_apex=Vector((-0.39, -0.04, 0.86)), tri_mode="alt")

    # Thick snow dusting/crust perched across the front cap brim and fold (as in kardan_adam.jpg).
    p.mound(kp.flat(1.04), 0.02, -0.15, 0.16, 0.11, 0.075, n=8)
    p.mound(kp.flat(1.31), -0.09, 0.02, 0.11, 0.09, 0.065, n=7)


# --- registry, preview sheet & entrypoint ---------------------------------

# Exact number order 38-47: key -> (number, builder, width, depth, solid_up_to)
PARTS = {
    "korkuluk":    (38, korkuluk,    4, 1, 0.98),
    "kar_yigini":  (39, kar_yigini,  4, 1, 0.98),
    "ucurum":      (40, ucurum,      8, 2, 2.20),
    "cam_korusu":  (41, cam_korusu,  4, 4, 0.0),
    "ev_arkasi":   (42, ev_arkasi,  10, 3, 2.20),
    "sandik":      (43, sandik,      1, 1, 0.0),
    "kova":        (44, kova,        1, 1, 0.0),
    "kutuk":       (45, kutuk,       1, 1, 0.0),
    "cuval":       (46, cuval,       1, 1, 0.0),
    "kardan_adam": (47, kardan_adam, 1, 1, 0.0),
}


def render_sheet(built):
    """Two concept+model pairs per row in exact number order 38-47, saved to more_neon.png."""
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
    camera.data.clip_end = 250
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

    pairs_per_row = 2
    rows = math.ceil(len(built) / pairs_per_row)
    canvas = np.ones((rows * size, pairs_per_row * 2 * size, 4), dtype=np.float32)
    way = Vector((0.75, -1, 0.85)).normalized()
    turn = way.to_track_quat("Z", "Y")
    for obj in (o for objects in built.values() for o in objects):
        obj.hide_render = True

    with tempfile.TemporaryDirectory() as temp:
        for i, (key, objects) in enumerate(built.items()):
            num = PARTS[key][0]
            for obj in objects:
                obj.hide_render = False
            seen = [turn.inverted() @ v.co for o in objects for v in o.data.vertices]
            low = Vector(min(c[a] for c in seen) for a in range(3))
            high = Vector(max(c[a] for c in seen) for a in range(3))
            scale = max(high.x - low.x, (high.y - low.y) * 1.12) * 1.14
            camera.data.ortho_scale = scale
            camera.rotation_euler = turn.to_euler()
            camera.location = turn @ ((low + high) / 2 - Vector((0, scale * 0.04, 0))) + way * 60
            text.data.body = f"{num} {key}"
            text.data.size = scale * 0.055
            text.location = (0, -scale * 0.475, -2)
            path = Path(temp) / f"{key}.png"
            scene.render.filepath = str(path)
            bpy.ops.render.render(write_still=True)
            for obj in objects:
                obj.hide_render = True

            top = (rows - 1 - i // pairs_per_row) * size
            left = (i % pairs_per_row) * 2 * size
            for offset, source in ((0, kp.THEME / "img" / f"{key}.jpg"), (size, path)):
                image = bpy.data.images.load(str(source))
                image.scale(size, size)
                pixels = np.empty(size * size * 4, dtype=np.float32)
                image.pixels.foreach_get(pixels)
                bpy.data.images.remove(image)
                canvas[top:top + size, left + offset:left + offset + size] = pixels.reshape(size, size, 4)

    result = bpy.data.images.new("Sheet", pairs_per_row * 2 * size, rows * size)
    result.pixels.foreach_set(canvas.ravel())
    result.filepath_raw = str(PREVIEW)
    result.file_format = "PNG"
    result.save()
    print(f"PREVIEW {PREVIEW}", flush=True)


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    keys = [a for a in args if a != "--sheet"] or list(PARTS)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    kp.OUTPUT.mkdir(parents=True, exist_ok=True)
    built = {}
    for key in keys:
        _, build, width, depth, solid = PARTS[key]
        part = kp.Part(key)
        extra = build(part) or []
        objects = [item.finish(width, depth) for item in [part, *extra]]
        for child in objects[1:]:
            child.parent = objects[0]
        bpy.context.view_layer.update()
        kp.report(key, objects, width, depth, solid)
        kp.export(key, objects)
        built[key] = objects
    if not args or "--sheet" in args:
        render_sheet(built)


if __name__ == "__main__":
    main()
