"""Bake charging.fbx onto both shipped Goku rigs without re-exporting their meshes."""

from pathlib import Path
import sys

import bpy

sys.path.insert(0, str(Path(__file__).resolve().parent))
from export_authored_character_fbx import (
    CHARACTERS, PROJECT_ROOT, assign_action_slot, build_clean_export_rig,
    delete_imported_objects, find_armature, find_mesh, import_animation,
    keep_only_target_objects, retarget_deform_action,
)


def export_charge(blend, output, source_path):
    bpy.ops.wm.open_mainfile(filepath=str(blend))
    authored_rig = find_armature()
    mesh = find_mesh(authored_rig)
    keep_only_target_objects(authored_rig, mesh, [])
    rig, _ = build_clean_export_rig(authored_rig, mesh)
    rest = {bone.name: bone.matrix.copy() for bone in rig.pose.bones}

    imported, source, source_action = import_animation(source_path)
    action, matched, frames = retarget_deform_action(
        rig, source, source_action, "charging", rest)
    delete_imported_objects(imported)
    assign_action_slot(rig, action)
    bpy.context.scene.frame_set(0)
    bpy.context.scene.frame_start = 1
    bpy.context.scene.frame_end = frames
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.fbx(
        filepath=str(output), use_selection=True, object_types={"ARMATURE"},
        add_leaf_bones=False, use_armature_deform_only=True,
        bake_anim=True, bake_anim_use_all_bones=False, bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=False, bake_anim_simplify_factor=0.0,
    )
    print(f"GYMCHAOS_GOKU_CHARGE_EXPORT_OK {output} frames={frames} matched={matched}")


if __name__ == "__main__":
    default = CHARACTERS["goku"]
    source_path = default["clips"] / "charging.fbx"
    export_charge(default["blend"], default["output"].with_name("goku_charging.fbx"), source_path)
    export_charge(PROJECT_ROOT / "Assets/BodyBuilders/remake/goku.blend",
                  default["output"].parents[1] / "Remake/goku_charging.fbx", source_path)
