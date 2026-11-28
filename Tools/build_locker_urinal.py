"""Build the locker room wall-hung urinal. Blender metres, front along -Y."""

from math import cos, pi, sin
from pathlib import Path

import bmesh
import bpy


ROOT = Path(__file__).resolve().parent.parent
EXPORT = ROOT / "GymChaos/Assets/StreamingAssets/BodyBuilders/items/locker_urinal.glb"
SOURCE = ROOT / "Assets/LockerRecreation/locker_urinal.blend"


def material(name, color, roughness, metallic=0.0):
    result = bpy.data.materials.new(name)
    result.use_nodes = True
    shader = result.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*color, 1.0)
    shader.inputs["Roughness"].default_value = roughness
    shader.inputs["Metallic"].default_value = metallic
    return result


def cylinder(name, radius, length, position, surface, rotation=(0, 0, 0)):
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=24, radius=radius, depth=length, location=position, rotation=rotation
    )
    obj = bpy.context.object
    obj.name = name
    obj.data.materials.append(surface)
    for face in obj.data.polygons:
        face.use_smooth = len(face.vertices) == 4
    bevel = obj.modifiers.new("Machined edge", "BEVEL")
    bevel.width = min(radius * 0.18, length * 0.18, 0.004)
    bevel.segments = 2
    return obj


def ceramic_body(porcelain):
    # Back plate, rounded lip and continuous washout bowl down to the drain.
    # The lower lip projects out while the top sits close to the wall.
    rings = [
        (0.158, 0.565, 0.012, 0.000, 0.330),
        (0.192, 0.592, 0.064, 0.050, 0.333),
        (0.209, 0.593, 0.174, 0.263, 0.338),
        (0.206, 0.580, 0.195, 0.273, 0.341),
        (0.187, 0.549, 0.198, 0.255, 0.348),
        (0.169, 0.499, 0.178, 0.227, 0.353),
        (0.137, 0.394, 0.109, 0.174, 0.333),
        (0.090, 0.259, 0.079, 0.153, 0.274),
        (0.048, 0.119, 0.121, 0.164, 0.189),
        (0.028, 0.032, 0.159, 0.010, 0.122),
    ]
    sides = 32
    vertices = []
    for width, height, depth, rake, centre in rings:
        for index in range(sides):
            angle = 2.0 * pi * index / sides
            x, v = cos(angle), sin(angle)
            # Softly squared on top, tapered toward the lower rim.
            half_height = height * (0.45 if v >= 0 else 0.55)
            flare = 0.88 + 0.12 * (0.5 + 0.5 * v)
            projection = depth - rake * v * 0.5 + 0.04 * x * x * min(1.0, rake * 4)
            vertices.append((width * x * flare, -projection, centre + half_height * v))
    faces = [tuple(reversed(range(sides)))]
    for ring in range(len(rings) - 1):
        for index in range(sides):
            a = ring * sides + index
            b = ring * sides + (index + 1) % sides
            faces.append((a, b, b + sides, a + sides))
    faces.append(tuple(range(len(vertices) - sides, len(vertices))))

    mesh = bpy.data.meshes.new("Wall-hung porcelain")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    assert all(edge.is_manifold for edge in bm.edges)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new("Continuous washout bowl", mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(porcelain)
    for face in mesh.polygons:
        face.use_smooth = len(face.vertices) == 4
    return obj


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    porcelain = material("Glazed off-white ceramic", (0.88, 0.90, 0.88), 0.22)
    chrome = material("Brushed chrome", (0.52, 0.56, 0.59), 0.27, 0.85)
    dark = material("Drain recess", (0.06, 0.065, 0.067), 0.46)
    bowl = ceramic_body(porcelain)
    cylinder("Outlet strainer", 0.026, 0.008, (0, -0.178, 0.123), chrome, (1.12, 0, 0))
    cylinder("Outlet holes", 0.015, 0.008, (0, -0.183, 0.126), dark, (1.12, 0, 0))
    cylinder("Flush tailpiece", 0.015, 0.144, (0, -0.090, 0.651), chrome)
    cylinder("Coupling nut", 0.025, 0.028, (0, -0.090, 0.591), chrome)
    cylinder("Piston flush valve", 0.039, 0.069, (0, -0.090, 0.746), chrome)
    cylinder("Flush bonnet", 0.047, 0.018, (0, -0.090, 0.786), chrome)
    cylinder("Wall supply stem", 0.017, 0.100, (0, -0.050, 0.741), chrome, (pi / 2, 0, 0))
    cylinder("Wall escutcheon", 0.039, 0.015, (0, -0.009, 0.741), chrome, (pi / 2, 0, 0))
    cylinder("Flush handle", 0.014, 0.058, (0.055, -0.090, 0.746), chrome, (0, pi / 2, 0))
    SOURCE.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE))

    # Keep the part origins editable in the source and export one runtime renderer.
    for part in bpy.context.scene.objects:
        bpy.context.view_layer.objects.active = part
        for modifier in list(part.modifiers):
            bpy.ops.object.modifier_apply(modifier=modifier.name)
    bpy.ops.object.select_all(action="SELECT")
    bpy.context.view_layer.objects.active = bowl
    bpy.ops.object.join()
    bpy.ops.export_scene.gltf(filepath=str(EXPORT), export_format="GLB")


if __name__ == "__main__":
    main()
