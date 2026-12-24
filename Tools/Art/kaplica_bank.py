"""Build the Kaplica stream bank FBXs (kiyi_1..3, kiyi_tas) and a preview.

blender -b --factory-startup -P Tools/Art/kaplica_bank.py
+Y is land, -Y is water, z=0 is ground, water surface -0.25, bed -0.6.
"""

import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from kaplica_props import THEME, Part, export  # noqa: E402

HALF = 0.52  # 1 m segment plus 2 cm overlap at each end
FRONT, BACK, BED, TOP = -0.25, 0.35, -0.6, 0.12


def slab(p, x, y, z, mat, tilt=0.012, n=7):
    """Chunky flat stone filling the (min, max) pairs: a rounded, chipped block outline."""
    cx, cy, rx, ry = sum(x) / 2, sum(y) / 2, (x[1] - x[0]) / 2, (y[1] - y[0]) / 2
    h = z[1] - z[0]
    lean = (p.j(tilt), p.j(tilt))
    outline = []
    for i in range(n):
        a = math.tau * (i + p.j(0.25)) / n
        c, s = math.cos(a), math.sin(a)
        k = min(1.0, p.r.uniform(0.88, 1.06)) / (abs(c) ** 7 + abs(s) ** 7) ** (1 / 7)
        outline.append((c * k, s * k))
    points = []
    for t, k in ((0, 0.9), (0.25, 1.0), (0.7, 0.99), (1, 0.87)):
        for c, s in outline:
            edge = p.j(0.05) if 0 < t < 1 else 0
            points.append((cx + rx * c * k, cy + ry * s * k,
                           z[0] + h * (t + edge) + (c * lean[0] + s * lean[1] if t == 1 else 0)))
    p.hull(points, mat)


def course(p, cuts, y, z, mats, wander=0.02):
    edges = [-HALF, *cuts, HALF]
    for i, (a, b) in enumerate(zip(edges, edges[1:])):
        slab(p, (a + 0.004, b - 0.004), (y[0] + abs(p.j(wander)), y[1]),
             (z[0], z[1] + p.j(0.015)), mats[i % len(mats)])


def snow_lip(p, tongues, icicles):
    """Rounded bank of snow. Both ends share one flat profile so any two segments meet cleanly."""
    inner = [-0.48 + 0.08 * i for i in range(13)]
    xs = [-HALF, *inner, HALF]
    rows, verts, lips = 7, [], []
    for i, x in enumerate(xs):
        end = i < 2 or i > len(xs) - 3
        j = (lambda amount: 0) if end else p.j
        reach = 0 if end else max((d * max(0, 1 - abs((x - c) / w) ** 3.5) for c, w, d in tongues), default=0)
        front = 0.0 - reach + j(0.016)
        hang = 0.075 * min(1, reach / 0.2) ** 3 * (1 if end else p.r.uniform(0.55, 1.1))
        lips.append((x, front + 0.014, 0.05 - hang))
        profile = ((front + 0.05, -0.02), (front - 0.01, 0.035 - hang), (front - 0.004, 0.078 - hang * 0.35),
                   (front + 0.045 + j(0.012), 0.103 + j(0.008)), (0.13 + j(0.03), 0.106 + j(0.009)),
                   (0.235 + j(0.025), 0.046 + j(0.008)), (BACK, -0.008))
        if abs(x) == HALF:  # the overlap dips under the neighbour instead of lying coplanar with it
            profile = [(y + 0.006 * (k in (1, 2)), z - 0.007 * (k > 1)) for k, (y, z) in enumerate(profile)]
        verts += [(x + (j(0.018) if 2 < k < 6 else 0), y, z) for k, (y, z) in enumerate(profile)]
    faces = [tuple(range(rows)), tuple(range(len(verts) - rows, len(verts)))]
    for i in range(len(xs) - 1):
        for k in range(rows):
            a, b = i * rows + k, i * rows + (k + 1) % rows
            faces += ([(a, b, b + rows), (a, b + rows, a + rows)] if p.r.random() < 0.5
                      else [(a, b, a + rows), (b, b + rows, a + rows)])
    p.add(verts, faces, "snow")
    for x, length in icicles:  # rooted inside the hanging lip
        p.icicle(min(lips, key=lambda lip: abs(lip[0] - x)), length, 0.02)


def bank(p, low, mid, cap, caps, tongues, icicles):
    p.box((-0.5, 0.5), (-0.15, 0.28), (BED, 0.0), "stone_dark", 0, 0)  # closes the joints
    course(p, low, (-0.25, 0.1), (BED, -0.33), ("stone_dark", "stone"))
    course(p, mid, (-0.215, 0.1), (-0.36, -0.1), ("stone", "stone_dark", "stone"))
    course(p, cap, (-0.222, 0.15), (-0.115, 0.055), caps, 0.035)
    snow_lip(p, tongues, icicles)


def kiyi_1(p):
    bank(p, (-0.12, 0.24), (-0.27, 0.1), (-0.1, 0.24), ("stone",), ((-0.27, 0.19, 0.235), (0.3, 0.12, 0.07)),
         ((-0.32, 0.13), (-0.24, 0.2), (-0.16, 0.1)))


def kiyi_2(p):
    bank(p, (-0.25, 0.15), (-0.08, 0.3), (-0.28, 0.1), ("stone_dark", "stone", "stone"),
         ((-0.12, 0.13, 0.1), (0.29, 0.14, 0.235)), ((0.24, 0.12), (0.32, 0.19)))


def kiyi_3(p):
    bank(p, (0.02,), (-0.3, 0.02, 0.28), (0.06,), ("stone",), ((0.02, 0.25, 0.12), (0.12, 0.13, 0.235)),
         ((0.08, 0.16), (0.16, 0.1)))


def kiyi_tas(p):
    p.rock((0, 0, 0), 0.265, 0.235, 0.27, "stone", 8, ((0, 0.82), (0.3, 1), (0.68, 0.88), (1, 0.52)))
    p.drape(p.bm, 0, 0, 0.085, n=10, thick=0.016, peak=0.04)


def finish(p, box):
    """Part.finish clamps to a centred box above z=0, so borrow it in a shifted frame."""
    (x0, x1), (y0, y1), (z0, z1) = box
    move = Vector(((x0 + x1) / 2, (y0 + y1) / 2, z0))
    for v in p.bm.verts:
        v.co -= move
    obj = p.finish(x1 - x0, y1 - y0)
    obj.data.transform(Matrix.Translation(move))
    tris = sum(len(f.vertices) - 2 for f in obj.data.polygons)
    low, high = ([round(pick(v.co[i] for v in obj.data.vertices), 3) for i in range(3)] for pick in (min, max))
    print(f"KIT {p.name}: {low} .. {high}, {tris} tris, trimmed {obj['spill']:.3f}", flush=True)
    assert tris < 800, p.name
    assert all(low[i] >= box[i][0] - 1e-3 and high[i] <= box[i][1] + 1e-3 for i in range(3)), p.name
    return obj


def plain(name, color, alpha=1.0):
    result = bpy.data.materials.new(name)
    result.use_nodes = True
    shader = result.node_tree.nodes["Principled BSDF"]
    shader.inputs["Base Color"].default_value = (*color, 1)
    shader.inputs["Alpha"].default_value = alpha
    return result


def preview(built):
    """Six segments with ground, water and bed: water-side close-up above, game-like high view below."""
    scene = bpy.context.scene
    for i in range(6):
        copy = bpy.data.objects.new(f"seg{i}", built[f"kiyi_{i % 3 + 1}"].data)
        copy.location.x = i - 2.5
        scene.collection.objects.link(copy)
    for key in ("kiyi_1", "kiyi_2", "kiyi_3"):
        built[key].hide_render = True
    built["kiyi_tas"].location = (2.2, -0.85, BED + 0.28)
    for name, y, z, color, alpha in (("Ground", 5.3, 0, (0.8, 0.84, 0.93), 1),
                                     ("Water", -5, -0.25, (0.11, 0.55, 0.52), 0.45),
                                     ("Bed", -5, BED, (0.16, 0.15, 0.19), 1)):
        bpy.ops.mesh.primitive_plane_add(size=10, location=(0, y, z))
        bpy.context.object.data.materials.append(plain(name, color, alpha))
    world = scene.world = bpy.data.worlds.new("Studio")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.62, 0.7, 0.85, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.42
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
    sun.data.energy, sun.data.angle, sun.data.color = 2.1, 0.05, (1, 0.94, 0.86)
    sun.rotation_euler = Vector((0.45, 0.55, -1)).to_track_quat("-Z", "Y").to_euler()
    scene.collection.objects.link(sun)
    camera = scene.camera = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    camera.data.type = "ORTHO"
    scene.collection.objects.link(camera)
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 32
    scene.view_settings.view_transform = "Standard"
    width, height = scene.render.resolution_x, scene.render.resolution_y = 1800, 640
    target = THEME / "bank.png"
    scene.render.filepath = str(target)
    shots = []
    for way, scale, x in (((0.25, -1, 0.5), 3.5, 1.2), ((0.3, -1, 1.5), 6.6, 0)):
        way = Vector(way).normalized()
        camera.rotation_euler = way.to_track_quat("Z", "Y").to_euler()
        camera.location = Vector((x, -0.2, -0.2)) + way * 20
        camera.data.ortho_scale = scale
        bpy.ops.render.render(write_still=True)
        image = bpy.data.images.load(str(target), check_existing=False)
        pixels = np.empty(width * height * 4, dtype=np.float32)
        image.pixels.foreach_get(pixels)
        shots.insert(0, pixels.reshape(height, width, 4))
        bpy.data.images.remove(image)
    sheet = bpy.data.images.new("Sheet", width, height * 2)
    sheet.pixels.foreach_set(np.concatenate(shots).ravel())
    sheet.filepath_raw, sheet.file_format = str(target), "PNG"
    sheet.save()


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    segment = ((-HALF, HALF), (FRONT, BACK), (BED, TOP))
    built = {}
    for build, box in ((kiyi_1, segment), (kiyi_2, segment), (kiyi_3, segment),
                       (kiyi_tas, ((-0.26, 0.26), (-0.25, 0.25), (0, 0.36)))):
        part = Part(build.__name__)
        build(part)
        built[part.name] = finish(part, box)
        export(part.name, [built[part.name]])
    preview(built)


if __name__ == "__main__":
    main()
