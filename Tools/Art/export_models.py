"""Build the Winter FBXs and their preview with Blender in background mode."""

import math
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Matrix, Vector

ROOT = Path(__file__).resolve().parents[2]
THEMES = ROOT / ".claude" / "themes"
OUTPUT = ROOT / "Assets" / "Resources" / "Winter"
PREVIEW = THEMES / "work" / "models.png"

sys.dont_write_bytecode = True
sys.path.insert(0, str(THEMES))
from bl_run import linear, load, mat


def mesh_object(name, vertices, faces, materials, indices=()):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    for material in materials:
        mesh.materials.append(material)
    bm = bmesh.new()
    bm.from_mesh(mesh)
    for face, index in zip(bm.faces, indices):
        face.material_index = index
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def ring_faces(rings, sides):
    faces = [tuple(reversed(range(sides)))]
    for ring in range(rings - 1):
        start = ring * sides
        for side in range(sides):
            a, b = start + side, start + (side + 1) % sides
            faces.append((a, b, b + sides, a + sides))
    faces.append(tuple(range((rings - 1) * sides, rings * sides)))
    return faces


def root_branch(name, path, materials):
    """Sweep a faceted, tapering cross section along a bark ridge or root."""
    sides = 6
    centers = [Vector(point) for point, _, _ in path]
    vertices = []
    for i, (center, (_, width, depth)) in enumerate(zip(centers, path)):
        tangent = (centers[min(i + 1, len(path) - 1)] - centers[max(i - 1, 0)]).normalized()
        across = Vector((1, 0, 0))
        across = (across - tangent * across.dot(tangent)).normalized()
        radial = tangent.cross(across).normalized()
        for side in range(sides):
            angle = math.tau * (side + 0.5) / sides + 0.13 * math.sin(i * 2.4)
            ridge = 1 + 0.15 * math.sin(6.4 * i + 2.1 * side)
            vertices.append(center + ridge * (across * width * math.cos(angle)
                                              + radial * depth * math.sin(angle)))
    faces = ring_faces(len(path), sides)
    # Repeat bands along the grain so the light and dark bark follow the root.
    indices = [1] + [index for _ in path[1:] for index in (0, 1, 1, 2, 1, 0)] + [1]
    mesh_object(name, vertices, faces, materials, indices)


def ice_crystal(name, start, end, radius, material):
    start, end = Vector(start), Vector(end)
    direction = (end - start).normalized()
    across = Vector((1, 0, 0))
    across = (across - direction * across.dot(direction)).normalized()
    other = direction.cross(across)
    vertices = [start]
    for t, size, twist in ((0.10, 0.78, 0.12), (0.47, 1.0, -0.11), (0.79, 0.86, 0.03)):
        for i in range(6):
            angle = math.tau * i / 6 + twist
            center = start.lerp(end, t + 0.036 * math.sin(i * 2.0 + t))
            vertices.append(center + radius * size * (across * math.cos(angle)
                                                       + other * math.sin(angle)))
    vertices.append(end)
    faces = []
    for i in range(6):
        a, b = 1 + i, 1 + (i + 1) % 6
        faces.extend(((0, b, a), (a + 12, b + 12, 19)))
        for offset in (0, 6):
            c, d = a + offset, b + offset
            if i % 2:
                faces.extend(((c, d, c + 6), (d, d + 6, c + 6)))
            else:
                faces.extend(((c, d, d + 6), (c, d + 6, c + 6)))
    mesh_object(name, vertices, faces, [material])


def staff():
    frost = mat("#e3ded4")
    bark = mat("#a99c91")
    shadow = mat("#655856")
    wood = (frost, bark, shadow)
    ice = mat("team", 0.07, 0.23, 0.28)
    ice.name = "Team_Ice"
    # Blender -Y becomes the muzzle direction in Unity.
    ice_crystal("main crystal", (0, 0.17, 0.015), (0, -0.49, 0.045), 0.106, ice)
    root_branch("swept handle", [
        ((0, 0.23, 0.065), 0.073, 0.060),
        ((0, 0.365, 0.080), 0.069, 0.068),
        ((0, 0.422, 0.020), 0.061, 0.059),
        ((0.007, 0.445, -0.096), 0.056, 0.048),
        ((-0.004, 0.402, -0.191), 0.049, 0.040),
        ((0, 0.310, -0.224), 0.038, 0.029),
        ((0, 0.238, -0.194), 0.004, 0.005),
    ], wood)
    root_branch("crown", [
        ((0, 0.46, 0.122), 0.009, 0.005),
        ((0, 0.354, 0.109), 0.079, 0.043),
        ((0, 0.222, 0.067), 0.076, 0.061),
        ((0, 0.106, 0.127), 0.072, 0.047),
        ((-0.016, -0.027, 0.120), 0.082, 0.033),
        ((-0.002, -0.146, 0.130), 0.063, 0.024),
        ((0.019, -0.257, 0.098), 0.006, 0.006),
    ], wood)
    root_branch("raised brow", [
        ((-0.034, 0.228, 0.079), 0.036, 0.023),
        ((-0.033, 0.126, 0.144), 0.036, 0.028),
        ((-0.018, 0.093, 0.189), 0.005, 0.004),
    ], wood)
    for side in (-1, 1):
        root_branch("split cradle", [
            ((0.046 * side, 0.307, 0.049), 0.030, 0.045),
            ((0.061 * side, 0.174, -0.019), 0.043, 0.045),
            ((0.072 * side, 0.051, -0.066), 0.038, 0.040),
            ((0.057 * side, -0.105, -0.090), 0.035, 0.028),
            ((0.083 * side, -0.203, -0.056), 0.027, 0.024),
            ((0.089 * side, -0.276, 0.008), 0.006, 0.005),
        ], wood)
    root_branch("wound root", [
        ((-0.062, 0.071, -0.078), 0.025, 0.022),
        ((-0.106, 0.028, -0.027), 0.024, 0.018),
        ((-0.112, -0.024, 0.040), 0.020, 0.017),
        ((-0.072, -0.078, 0.111), 0.024, 0.016),
        ((-0.015, -0.102, 0.143), 0.017, 0.015),
        ((0.073, -0.194, 0.118), 0.005, 0.004),
    ], (bark, frost, shadow))
    root_branch("front binding", [
        ((0.043, -0.125, -0.074), 0.023, 0.018),
        ((-0.052, -0.203, -0.066), 0.027, 0.020),
        ((-0.103, -0.208, -0.039), 0.021, 0.019),
        ((-0.112, -0.182, 0.037), 0.020, 0.015),
        ((-0.076, -0.208, 0.084), 0.016, 0.014),
        ((-0.038, -0.271, 0.113), 0.005, 0.005),
    ], (bark, bark, shadow))
    root_branch("bark split along handle", [
        ((-0.038, 0.313, 0.102), 0.022, 0.020),
        ((-0.063, 0.379, 0.049), 0.017, 0.024),
        ((-0.054, 0.409, -0.073), 0.016, 0.019),
        ((-0.039, 0.376, -0.165), 0.010, 0.013),
        ((-0.028, 0.328, -0.192), 0.003, 0.004),
    ], (frost, bark, shadow))
    root_branch("rearward splinter", [
        ((-0.039, 0.274, 0.068), 0.031, 0.035),
        ((-0.067, 0.190, 0.022), 0.029, 0.026),
        ((-0.092, 0.111, -0.047), 0.026, 0.016),
        ((-0.095, 0.081, -0.103), 0.004, 0.004),
    ], wood)


def shard():
    ice_crystal("ice splinter", (-0.009, 0.0, -0.12), (0.025, -0.015, 0.13),
                0.043, mat("#78b9e3", 0.0, 0.24, 0.16))
    ice_crystal("fractured flank", (-0.011, 0, -0.101), (-0.061, 0.024, 0.024),
                0.025, mat("#b6e4f1", 0.0, 0.31, 0.08))


def bevel_cube(name, location, size, width, material):
    bpy.ops.mesh.primitive_cube_add(size=1, location=location)
    obj = bpy.context.object
    obj.name = name
    obj.data.transform(Matrix.Diagonal((*size, 1)))
    obj.data.materials.append(material)
    bevel = obj.modifiers.new("Cut edges", "BEVEL")
    bevel.width = width


def tower_crown():
    team = mat("team", 1.25, 0.28, 0.1)
    # The open brass/stone tower retains its side rings. Give the cap a separate,
    # uninterrupted team surface for a near-vertical spectator camera.
    bevel_cube("crown mount", (0, 0, 3.67), (0.41, 0.41, 0.14), 0.035,
               mat("#606675", 0.0, 0.72, 0.0))
    bevel_cube("team crown", (0, 0, 3.76), (0.33, 0.33, 0.065), 0.027, team)
    ice_crystal("slate finial", (0, 0, 3.74), (0, 0, 4.01), 0.124,
                mat("#6c7384", 0.0, 0.65, 0.10))
    for side in (-1, 1):
        ice_crystal("pedestal ice inlay", (side * 0.44, -0.47, 0.235),
                    (side * 0.44, -0.59, 0.25), 0.057, team)
        ice_crystal("pedestal ice inlay", (side * 0.44, 0.47, 0.235),
                    (side * 0.44, 0.59, 0.25), 0.057, team)


def seal_cover():
    # Meet the adjacent tiles at the raised buttresses. Recess the stone at
    # the height of the bronze bands so their faces and rivets stay exposed.
    stone = mat("#465267", 0.0, 0.84, 0.05)
    levels = [
        (0.00, 0.541, 0.19, 0.018), (0.36, 0.541, 0.18, 0.018),
        (0.45, 0.497, 0.15, 0.015), (0.63, 0.497, 0.15, 0.015),
        (0.72, 0.541, 0.17, 0.019), (1.34, 0.541, 0.16, 0.016),
        (1.42, 0.492, 0.15, 0.015), (1.59, 0.492, 0.15, 0.015),
        (1.68, 0.541, 0.17, 0.019), (1.84, 0.531, 0.17, 0.02),
        (1.94, 0.445, 0.15, 0.015),
    ]
    vertices = stone_rings(levels)
    mesh_object("opposing buttresses X", vertices, ring_faces(len(levels), 8), [stone])
    mesh_object("opposing buttresses Y", [(y, -x, z) for x, y, z in vertices],
                ring_faces(len(levels), 8), [stone])
    coping = [(1.91, 0.446, 0.446, 0.055), (1.984, 0.485, 0.485, 0.103),
              (2.055, 0.393, 0.393, 0.076)]
    mesh_object("frosted coping", stone_rings(coping), ring_faces(len(coping), 8),
                [mat("#9caec0"), mat("#687d96")],
                [1] + [1] * 8 + [0, 0, 1, 0, 0, 1, 0, 0] + [0])


def stone_rings(levels):
    return [(x, y, z) for z, a, b, cut in levels
            for x, y in ((-a + cut, -b), (a - cut, -b), (a, -b + cut), (a, b - cut),
                         (a - cut, b), (-a + cut, b), (-a, b - cut), (-a, -b + cut))]


def bounds(mesh):
    return [Vector(fn(axis) for axis in zip(*(vert.co for vert in mesh.vertices)))
            for fn in (min, max)]


def joined_model(name, build, fit, grounded=False):
    scene = bpy.context.scene
    before = set(scene.objects)
    build()
    bpy.context.view_layer.update()
    depsgraph = bpy.context.evaluated_depsgraph_get()
    objects = [obj for obj in scene.objects if obj not in before]
    vertices, faces, indices, materials = [], [], [], []
    for obj in objects:
        evaluated = obj.evaluated_get(depsgraph)
        part = evaluated.to_mesh()
        slot_map = []
        for material in part.materials:
            material = material.original
            if material not in materials:
                materials.append(material)
            slot_map.append(materials.index(material))
        offset = len(vertices)
        vertices.extend(evaluated.matrix_world @ vert.co for vert in part.vertices)
        for poly in part.polygons:
            faces.append(tuple(offset + i for i in poly.vertices))
            indices.append(slot_map[poly.material_index])
        evaluated.to_mesh_clear()
        # Leave the source objects out of the exported selection and preview.
        obj.hide_render = True
    result = mesh_object(name, vertices, faces, materials, indices)
    low, high = bounds(result.data)
    size = high - low
    origin = (low + high) * 0.5
    if grounded:
        origin.z = low.z
    scale = tuple(target / actual if target is not None else 1
                  for target, actual in zip(fit, size))
    result.data.transform(Matrix.Diagonal((*scale, 1)) @ Matrix.Translation(-origin))
    return result


def rename_materials(models):
    for material in {m for obj in models for m in obj.data.materials}:
        if material.name == "Team_Ice":
            continue
        color, glow, _, _ = material.name.split("_")
        if color == "team":
            material.name = "Team_Tower" if float(glow) >= 1 else "Team_TowerTrim"
        else:
            prefix = "Glow_" if float(glow) > 0 else "Surface_"
            material.name = prefix + color[1:].upper()


def validate(obj):
    low, high = bounds(obj.data)
    x, y, z = high - low
    center = (low + high) * 0.5
    tolerance = 1e-5

    def near(actual, expected):
        return abs(actual - expected) < tolerance

    assert obj.matrix_world == Matrix.Identity(4), obj.name
    assert near(center.x, 0) and near(center.y, 0), obj.name
    assert near(low.z if obj.name in ("tower", "cover") else center.z, 0), obj.name
    if obj.name == "tower":
        assert max(x, y) <= 1.5 + tolerance and near(z, 4.2)
        crown_hits = [obj.ray_cast((u, v, 5), (0, 0, -1))
                      for u in (-0.1, 0, 0.1) for v in (-0.1, 0, 0.1)]
        assert any(hit and obj.data.materials[obj.data.polygons[face].material_index]
                   .name.startswith("Team_") for hit, _, _, face in crown_hits)
    elif obj.name == "cover":
        assert near(x, 1) and near(y, 1) and near(z, 2)
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        closed = all(edge.is_manifold for edge in bm.edges)
        bm.free()
        assert closed, "Cover has open mesh edges"
    elif obj.name == "core":
        assert near(max(x, y, z), 0.6)
    elif obj.name == "staff":
        assert near(y, 0.95) and max(x, z) < y
        tip = min(obj.data.vertices, key=lambda v: v.co.y).index
        assert any(tip in p.vertices and obj.data.materials[p.material_index].name == "Team_Ice"
                   for p in obj.data.polygons)
    elif obj.name == "shard":
        assert near(z, 0.25) and max(x, y) < z
    print(f"{obj.name}: {x:.5f} x {z:.5f} x {y:.5f} m (Unity X/Y/Z), "
          f"{len(obj.data.polygons)} faces", flush=True)


def export(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    result = bpy.ops.export_scene.fbx(
        filepath=str(OUTPUT / f"{obj.name}.fbx"), use_selection=True,
        object_types={"MESH"}, axis_forward="-Z", axis_up="Y",
        bake_space_transform=True, global_scale=1.0, apply_scale_options="FBX_SCALE_UNITS",
        add_leaf_bones=False, bake_anim=False,
    )
    assert result == {"FINISHED"}, obj.name


def render(models):
    scene = bpy.context.scene
    bpy.ops.object.camera_add(location=(0, -9, 6.4))
    camera = bpy.context.object
    focus = Vector((0, 0, 1.9))
    camera.rotation_euler = (focus - camera.location).to_track_quat("-Z", "Y").to_euler()
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = 10.15
    scene.camera = camera
    for obj, x, y, z, scale, yaw in zip(
        models, (-3.55, -1.72, 1.20, 2.42, 3.60), (0.45, 0, -0.44, 0.92, -0.50),
        (0, 0, 0.83, 2.35, 0.64), (1, 1.18, 2.10, 3.65, 4.35),
        (19, -23, 82, 72, -18),
    ):
        obj.location = (x, y, z)
        obj.scale = (scale,) * 3
        obj.rotation_euler.z = math.radians(yaw)
    models[-1].rotation_euler.y = math.radians(22)
    bpy.ops.mesh.primitive_plane_add(size=200, location=(0, 0, -0.018))
    bpy.context.object.data.materials.append(mat("#a2b5c5"))
    world = bpy.data.worlds.new("Studio")
    scene.world = world
    if world.node_tree is None:
        world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = linear("#adc5e6")
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.32
    for name, location, energy, size, color in (
        ("Key", (-3, -6, 8), 1600, 4, (1.0, 0.92, 0.82)),
        ("Rim", (3, 4, 7), 1900, 5, (0.69, 0.83, 1.0)),
        ("Fill", (5, -3, 4), 260, 4, (0.80, 0.91, 1.0)),
    ):
        data = bpy.data.lights.new(name, "AREA")
        data.energy, data.shape, data.size, data.color = energy, "DISK", size, color
        light = bpy.data.objects.new(name, data)
        scene.collection.objects.link(light)
        light.location = location
        light.rotation_euler = (focus - light.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 20
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = 1450, 825
    scene.render.resolution_percentage = 100
    scene.render.filepath = str(PREVIEW)
    bpy.ops.render.render(write_still=True)


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1
    themes = load("agy")

    def tower():
        themes["agy_0"]["tower"]()
        tower_crown()

    def cover():
        themes["agy_0"]["cover_solid"]()
        seal_cover()

    models = [
        joined_model("tower", tower, (1.48, 1.48, 4.2), grounded=True),
        joined_model("cover", cover, (1, 1, 2), grounded=True),
        joined_model("core", themes["agy_1"]["core"], (None, None, None)),
        joined_model("staff", staff, (None, 0.95, None)),
        joined_model("shard", shard, (None, None, 0.25)),
    ]
    core = models[2]
    low, high = bounds(core.data)
    scale = 0.60 / max(high - low)
    core.data.transform(Matrix.Diagonal((scale, scale, scale, 1)))
    rename_materials(models)
    bpy.context.view_layer.update()
    for obj in models:
        validate(obj)
    OUTPUT.mkdir(parents=True, exist_ok=True)
    for obj in models:
        export(obj)
    render(models)


if __name__ == "__main__":
    main()
