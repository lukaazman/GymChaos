"""Build the road barrier (cabinet and boom arm) for the parking road.

Tools/Blender.ps1 -b --factory-startup -P Tools/build_road_barrier.py -- [render_dir]

Outputs GymChaos/Assets/StreamingAssets/BodyBuilders/outside/barrier/
road_barrier_post.glb and road_barrier_arm.glb, already at world size.

Blender -Y is Unity +Z (the direction the arm reaches), Blender +X is Unity -X
(toward the player when the Unity object keeps its default rotation). The arm
origin is the hinge. Colour factors are sRGB because RuntimeGlbSceneLoader
feeds them straight into Material.color; they mirror GymPalette.
"""
import math
import os
import sys

import bpy
from mathutils import Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
OUT_DIR = os.path.join(ROOT, "GymChaos", "Assets", "StreamingAssets", "BodyBuilders", "outside", "barrier")
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
RENDER_DIR = os.path.abspath(argv[0]) if argv else None

# Keep in step with GymRoadBarrier.
HINGE_HEIGHT = 1.14
ARM_PLANE = 0.232      # arm centre, clear of the cap and boss on the player side
ARM_REACH = 5.06       # hinge to tip
CABINET_X = 0.32
CABINET_Y = 0.44
CABINET_TOP = 1.34

STEEL = (0.3, 0.31, 0.32)
DARK = (0.06, 0.065, 0.07)
CONCRETE = (0.36, 0.355, 0.34)
WHITE = (0.86, 0.86, 0.82)
RED = (0.55, 0.09, 0.07)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def material(name, color, roughness, metallic=0.0):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    return mat


def box(name, mat, center, size, bevel=0.012):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=center)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.data.materials.append(mat)
    if bevel > 0.0:
        mod = obj.modifiers.new("Bevel", "BEVEL")
        mod.width = bevel
        mod.segments = 1
    return obj


def cylinder_x(name, mat, center, radius, length, segments=16):
    bpy.ops.mesh.primitive_cylinder_add(vertices=segments, radius=radius, depth=length,
                                        location=center, rotation=(0, math.pi / 2, 0))
    obj = bpy.context.active_object
    obj.name = name
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=False)
    obj.data.materials.append(mat)
    return obj


def join(name, objects, origin):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        bpy.context.view_layer.objects.active = obj
        obj.select_set(True)
        for mod in list(obj.modifiers):
            bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.context.view_layer.objects.active = objects[0]
    bpy.ops.object.join()
    obj = bpy.context.active_object
    obj.name = name
    bpy.context.scene.cursor.location = origin
    bpy.ops.object.origin_set(type="ORIGIN_CURSOR")
    return obj


def build_post():
    steel = material("Barrier cabinet steel", STEEL, 0.5, 0.4)
    dark = material("Barrier trim metal", DARK, 0.45, 0.6)
    concrete = material("Barrier plinth concrete", CONCRETE, 0.85)
    red = material("Barrier reflective red", RED, 0.3)
    lamp = material("Barrier signal lamp", RED, 0.25)
    parts = [
        box("Plinth", concrete, (0, 0, 0.05), (CABINET_X + 0.08, CABINET_Y + 0.08, 0.1)),
        box("Cabinet", steel, (0, 0, 0.1 + (CABINET_TOP - 0.1) * 0.5),
            (CABINET_X, CABINET_Y, CABINET_TOP - 0.1), 0.03),
        box("Cap", dark, (0, 0, CABINET_TOP + 0.025), (CABINET_X + 0.04, CABINET_Y + 0.04, 0.05)),
        box("Kick band", dark, (0, 0, 0.16), (CABINET_X + 0.012, CABINET_Y + 0.012, 0.1), 0.006),
        box("Reflective band", red, (0, 0, 0.82), (CABINET_X + 0.012, CABINET_Y + 0.012, 0.07), 0.004),
        # Service door seam and lock on the player face.
        box("Door", steel, (CABINET_X * 0.5 + 0.004, 0, 0.48), (0.012, CABINET_Y - 0.1, 0.5), 0.004),
        box("Lock", dark, (CABINET_X * 0.5 + 0.014, -0.1, 0.56), (0.012, 0.035, 0.07), 0.003),
        # Hinge boss the arm hub turns on.
        cylinder_x("Hinge boss", dark, (CABINET_X * 0.5 + 0.012, 0, HINGE_HEIGHT), 0.12, 0.024, 24),
        box("Lamp base", dark, (0, 0, CABINET_TOP + 0.065), (0.13, 0.13, 0.03), 0.006),
    ]
    bpy.ops.mesh.primitive_uv_sphere_add(segments=16, ring_count=8, radius=0.055,
                                         location=(0, 0, CABINET_TOP + 0.08))
    dome = bpy.context.active_object
    dome.name = "Lamp dome"
    dome.data.materials.append(lamp)
    for vertex in dome.data.vertices:
        if vertex.co.z < 0:
            vertex.co.z *= 0.1
    for poly in dome.data.polygons:
        poly.use_smooth = True
    parts.append(dome)
    return join("Barrier post", parts, (0, 0, 0))


def build_arm():
    dark = material("Barrier trim metal", DARK, 0.45, 0.6)
    white = material("Barrier reflective white", WHITE, 0.3)
    red = material("Barrier reflective red", RED, 0.3)
    parts = [
        cylinder_x("Hub", dark, (ARM_PLANE, 0, HINGE_HEIGHT), 0.1, 0.09, 24),
        cylinder_x("Hub pin", white, (ARM_PLANE + 0.05, 0, HINGE_HEIGHT), 0.03, 0.012, 12),
    ]
    start, end = 0.06, ARM_REACH - 0.05
    count = 11
    step = (end - start) / count
    for i in range(count):
        # The boom thins a little toward the tip.
        height = 0.13 - 0.05 * (i + 0.5) / count
        parts.append(box(f"Stripe {i}", red if i % 2 else white,
                         (ARM_PLANE, -(start + step * (i + 0.5)), HINGE_HEIGHT),
                         (0.055, step, height), 0.0))
    parts.append(box("Tip", dark, (ARM_PLANE, -(ARM_REACH - 0.025), HINGE_HEIGHT), (0.062, 0.05, 0.088), 0.008))
    parts.append(box("Arm clamp", dark, (ARM_PLANE, -0.16, HINGE_HEIGHT), (0.07, 0.2, 0.15), 0.01))
    return join("Barrier arm", parts, (0, 0, HINGE_HEIGHT))


def export(obj, path):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    location = obj.location.copy()
    # The arm file's origin is the hinge; the post file's is the ground.
    obj.location = (0, 0, 0)
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", export_apply=True,
                              use_selection=True, export_yup=True, export_materials="EXPORT")
    obj.location = location
    obj.data.calc_loop_triangles()
    print("BARRIER_EXPORTED", path, "triangles", len(obj.data.loop_triangles))


def render(name, position, target, lens=50):
    scene = bpy.context.scene
    camera = bpy.data.objects.new(name, bpy.data.cameras.new(name))
    scene.collection.objects.link(camera)
    camera.location = Vector(position)
    camera.data.lens = lens
    camera.rotation_euler = (Vector(target) - camera.location).to_track_quat("-Z", "Y").to_euler()
    scene.camera = camera
    scene.render.filepath = os.path.join(RENDER_DIR, name + ".png")
    bpy.ops.render.render(write_still=True)


def render_views(arm):
    scene = bpy.context.scene
    engines = [e.identifier for e in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    scene.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in engines else "BLENDER_EEVEE"
    scene.render.resolution_x, scene.render.resolution_y = 1200, 800
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("World")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.35, 0.4, 0.45, 1)
    scene.world = world
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
    scene.collection.objects.link(sun)
    sun.data.energy = 3.0
    sun.rotation_euler = (math.radians(45), math.radians(20), math.radians(40))
    box("Ground", material("Ground", (0.19, 0.19, 0.182), 0.9), (0, -2.5, -0.02), (6, 9, 0.04), 0.0)
    render("closed-front", (8.5, -2.5, 2.2), (0, -2.5, 0.8))
    render("closed-back", (-8.5, -2.5, 2.2), (0, -2.5, 0.8))
    render("closed-threequarter", (4.5, -7.5, 3.0), (0, -2.0, 0.7))
    render("cabinet-front", (1.9, -0.9, 1.5), (0, -0.15, 0.85), 45)
    render("cabinet-back", (-1.7, 1.2, 1.7), (0, -0.1, 0.85), 45)
    render("cabinet-side", (0.2, 2.2, 1.0), (0, 0, 0.85), 45)
    render("tip", (1.4, -5.9, 1.55), (0, -4.6, 1.1), 45)
    arm.rotation_mode = "XYZ"
    arm.rotation_euler = (math.radians(-45), 0, 0)
    render("half", (10, -3.0, 3.0), (0, -2.0, 2.0))
    arm.rotation_euler = (math.radians(-88), 0, 0)
    render("open-front", (11, -1.0, 3.5), (0, -0.5, 3.0))
    render("open-threequarter", (6, -6, 4.0), (0, -0.3, 2.8))
    render("open-cabinet", (1.9, -0.9, 1.7), (0, -0.1, 1.15), 45)
    arm.rotation_euler = (0, 0, 0)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    reset()
    post = build_post()
    arm = build_arm()
    export(post, os.path.join(OUT_DIR, "road_barrier_post.glb"))
    export(arm, os.path.join(OUT_DIR, "road_barrier_arm.glb"))
    if RENDER_DIR:
        os.makedirs(RENDER_DIR, exist_ok=True)
        render_views(arm)


main()
