"""Build the Fitness King medallion and the shared checkout monitor in Blender."""

import ast
from math import cos, pi, radians, sin
from pathlib import Path

import bpy


ROOT = Path(__file__).resolve().parent.parent
STREAMING = ROOT / "GymChaos/Assets/StreamingAssets/BodyBuilders/items"
SOURCE = ROOT / "Assets/LockerRecreation/gym_checkout_props.blend"
FONT = ROOT / "GymChaos/Assets/Resources/Fonts/Anton-Regular.ttf"


def material(name, color, roughness, metallic=0, emission=0):
    result = bpy.data.materials.new(name)
    result.use_nodes = True
    shader = result.node_tree.nodes["Principled BSDF"]
    shader.inputs["Base Color"].default_value = (*color, 1)
    shader.inputs["Roughness"].default_value = roughness
    shader.inputs["Metallic"].default_value = metallic
    shader.inputs["Emission Color"].default_value = (*color, 1)
    shader.inputs["Emission Strength"].default_value = emission
    return result


def mesh_object(name, vertices, faces, surface):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(surface)
    return obj


def plaque_ring(name, inner, outer, depth, surface):
    sides = 48
    vertices = [(radius * cos(i * 2 * pi / sides), depth, radius * sin(i * 2 * pi / sides))
                for radius in (inner, outer) for i in range(sides)]
    faces = [(i, i + sides, (i + 1) % sides + sides, (i + 1) % sides) for i in range(sides)]
    mesh_object(name, vertices, faces, surface)


def crown_points():
    source = ast.parse((ROOT / "Tools/build_player_tops.py").read_text(encoding="utf-8"))
    return next(ast.literal_eval(node.value) for node in source.body
                if isinstance(node, ast.Assign) and any(
                    isinstance(target, ast.Name) and target.id == "CROWN" for target in node.targets))


def lettering(word, font, surface, first, last, upright):
    for index, char in enumerate(word):
        angle = radians(first + (last - first) * index / (len(word) - 1))
        text = bpy.data.curves.new(char, type="FONT")
        text.body = char
        text.font = font
        text.size = 0.126
        text.align_x = "CENTER"
        text.align_y = "CENTER"
        text.resolution_u = 5
        obj = bpy.data.objects.new("Fitness King letter " + char, text)
        bpy.context.collection.objects.link(obj)
        obj.location = (0.315 * cos(angle), -0.013, 0.315 * sin(angle))
        obj.rotation_euler = (pi / 2, 0, 0)
        obj.rotation_euler.rotate_axis("Z", angle - radians(upright))
        text.materials.append(surface)


def crest():
    dark = material("Medallion black enamel", (0.012, 0.014, 0.016), 0.42)
    gold = material("Fitness King yellow", (0.96, 0.65, 0.035), 0.43, emission=0.12)
    bpy.ops.mesh.primitive_cylinder_add(vertices=48, radius=0.432, depth=0.026, rotation=(pi / 2, 0, 0))
    disc = bpy.context.object
    disc.name = "Fitness King enamel disc"
    disc.location.y = 0.001
    disc.data.materials.append(dark)
    plaque_ring("Raised outside rim", 0.398, 0.427, -0.014, gold)
    plaque_ring("Fine inner rim", 0.228, 0.237, -0.014, gold)
    points = [(0.355 * (x - 0.5), -0.015, 0.284 * (z - 0.5)) for x, z in crown_points()]
    mesh_object("Oversized shirt crown", points, [tuple(range(len(points)))], gold)
    font = bpy.data.fonts.load(str(FONT))
    lettering("FITNESS", font, gold, 145, 35, 90)
    lettering("KING", font, gold, 236, 304, 270)


def chamfered_box(name, size, position, surface, edge=0.004):
    bpy.ops.mesh.primitive_cube_add(size=1)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.location = position
    obj.data.materials.append(surface)
    bevel = obj.modifiers.new("Machined corners", "BEVEL")
    bevel.width = edge
    bevel.segments = 1
    return obj


def monitor():
    shell = material("Graphite ABS", (0.026, 0.034, 0.042), 0.47)
    bracket = material("Dark anodized aluminum", (0.061, 0.075, 0.087), 0.46, 0.42)
    bezel = material("Display bezel", (0.010, 0.014, 0.019), 0.44)
    glass = material("Smoked display", (0.040, 0.082, 0.106), 0.42, emission=0.16)
    interface = material("Checkout display ink", (0.15, 0.37, 0.44), 0.60, emission=0.18)
    power = material("Power LED", (0.09, 0.48, 0.48), 0.50, emission=0.4)
    chamfered_box("Weighted base", (0.34, 0.28, 0.035), (0, 0.044, 0.019), bracket, 0.016)
    chamfered_box("Support riser", (0.082, 0.081, 0.29), (0, 0.078, 0.175), shell, 0.012)
    chamfered_box("Swivel housing", (0.132, 0.089, 0.107), (0, 0.033, 0.327), bracket, 0.012)
    chamfered_box("Molded back", (0.59, 0.054, 0.365), (0, -0.040, 0.382), shell, 0.018)
    chamfered_box("Rear service cover", (0.40, 0.023, 0.204), (0, -0.005, 0.378), shell, 0.009)
    chamfered_box("Recessed ventilation strip", (0.260, 0.004, 0.029), (0, 0.007, 0.445), bezel, 0.001)
    for i in range(9):
        chamfered_box("Rear ventilation rib", (0.007, 0.004, 0.021),
                      ((i - 4) * 0.027, 0.010, 0.445), shell, 0.001)
    chamfered_box("Front bezel", (0.595, 0.025, 0.367), (0, -0.072, 0.383), bezel, 0.011)
    chamfered_box("Display glass", (0.546, 0.005, 0.308), (0, -0.086, 0.391), glass, 0.002)
    chamfered_box("Status light", (0.014, 0.003, 0.005), (0.249, -0.086, 0.224), power, 0.001)
    chamfered_box("Checkout header line", (0.507, 0.001, 0.011), (0, -0.089, 0.514), interface, 0.0003)
    for i, width in enumerate((0.169, 0.135, 0.154)):
        z = 0.462 - i * 0.041
        chamfered_box("Checkout item row", (width, 0.001, 0.009),
                      (-0.252 + width / 2, -0.089, z), interface, 0.0003)
        chamfered_box("Checkout price row", (0.043, 0.001, 0.009),
                      (0.213, -0.089, z), interface, 0.0003)


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    crest()
    badge_parts = list(bpy.context.scene.objects)
    monitor()
    monitor_parts = [obj for obj in bpy.context.scene.objects if obj not in badge_parts]
    bpy.ops.file.pack_all()
    SOURCE.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE))

    for file_name, parts in (("fitness_king_crest", badge_parts), ("checkout_monitor", monitor_parts)):
        bpy.ops.object.select_all(action="DESELECT")
        for part in parts:
            part.select_set(True)
        bpy.context.view_layer.objects.active = parts[0]
        bpy.ops.object.convert(target="MESH")
        bpy.ops.object.join()
        merged = bpy.context.object
        merged.name = file_name
        bpy.context.scene.cursor.location = (0, 0, 0)
        bpy.ops.object.origin_set(type="ORIGIN_CURSOR")
        bpy.ops.export_scene.gltf(filepath=str(STREAMING / (file_name + ".glb")),
                                  export_format="GLB", use_selection=True)


if __name__ == "__main__":
    main()
