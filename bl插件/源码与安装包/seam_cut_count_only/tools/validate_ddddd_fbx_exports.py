"""Round-trip validate the DDDDD FBX files with Blender 5.2's ufbx importer."""

import json
import math
import os
import sys

import bpy


EXPECTED = {
    "H": {1: 24},
    "T": {2: 24, 3: 72, 5: 64, 7: 64},
    "GL": {6: 64},
    "GR": {8: 64},
    "P": {4: 72, 9: 64, 11: 64},
    "SL": {10: 64},
    "SR": {12: 64},
}
LABELS = {
    "H": "头部", "T": "上衣", "GL": "左手套", "GR": "右手套",
    "P": "裤子", "SL": "左鞋", "SR": "右鞋",
}
STYLES = ("初始", "久经沙场")


def fail(errors, name, message):
    errors.append(f"{name}: {message}")


def warn(warnings, name, message):
    warnings.append(f"{name}: {message}")


def finite_vector(value):
    return all(math.isfinite(component) for component in value)


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for collection in (bpy.data.meshes, bpy.data.armatures, bpy.data.materials,
                       bpy.data.images, bpy.data.actions):
        for value in list(collection):
            collection.remove(value)


def import_fbx(path):
    """Use Blender 5.x's native C++/ufbx importer, never the legacy Python importer."""
    if bpy.app.version < (5, 2, 0):
        raise RuntimeError(
            "This validator targets Blender 5.2.0 LTS or newer; current version is %s" %
            bpy.app.version_string)
    result = bpy.ops.wm.fbx_import(
        filepath=path,
        use_anim=False,
        use_custom_normals=True,
        use_custom_props=True,
        ignore_leaf_bones=False,
        validate_meshes=True,
    )
    if 'FINISHED' not in result:
        raise RuntimeError("Blender 5.2 FBX import failed: %s" % path)


def inspect_file(path, style, slot, errors, warnings):
    name = os.path.basename(path)
    clear_scene()
    import_fbx(path)
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    armatures = [obj for obj in bpy.context.scene.objects if obj.type == "ARMATURE"]
    if len(meshes) != 1:
        fail(errors, name, f"expected one mesh, got {len(meshes)}")
        return {"file": name, "status": "FAIL"}
    if len(armatures) != 1:
        fail(errors, name, f"expected one armature, got {len(armatures)}")
    obj = meshes[0]
    mesh = obj.data
    materials = [slot.material.name for slot in obj.material_slots if slot.material]
    if not materials:
        # DDDDD deliberately assigns materials in Unity. The current FBX files do
        # not contain material records in either Blender 3.6's legacy importer or
        # Blender 5.2's ufbx importer, so this is diagnostic rather than structural.
        warn(warnings, name, "FBX contains no material records; Unity-side material assignment is required")
    modifiers = [modifier for modifier in obj.modifiers
                 if modifier.type == "ARMATURE" and modifier.object]
    if len(modifiers) != 1:
        fail(errors, name, f"expected one armature modifier, got {len(modifiers)}")
    if not finite_vector(obj.scale) or any(abs(abs(value) - 1.0) > 1.0e-5 for value in obj.scale):
        fail(errors, name, f"mesh object scale is not baked: {tuple(obj.scale)}")
    if len(mesh.uv_layers) < 2:
        fail(errors, name, f"expected UV2, got {len(mesh.uv_layers)} UV layers")
        return {"file": name, "status": "FAIL", "vertices": len(mesh.vertices)}

    layer = mesh.uv_layers[1]
    roles = {}
    role_vertices = {}
    for loop in mesh.loops:
        value = layer.data[loop.index].uv
        role = int(round(value.x))
        identity = int(round(value.y))
        if role < 1 or role > 12 or identity < 1:
            continue
        roles.setdefault(role, set()).add(identity)
        role_vertices.setdefault(role, {}).setdefault(identity, set()).add(loop.vertex_index)

    expected = EXPECTED[slot]
    if set(roles) != set(expected):
        fail(errors, name, f"roles={sorted(roles)} expected={sorted(expected)}")
    for role, count in expected.items():
        ids = roles.get(role, set())
        if ids != set(range(1, count + 1)):
            fail(errors, name, f"R{role} IDs are not exactly 1..{count}")
        duplicates = [identity for identity, vertices in role_vertices.get(role, {}).items()
                      if len(vertices) != 1]
        if duplicates:
            fail(errors, name, f"R{role} IDs map to multiple vertices: {duplicates[:8]}")

    armature = modifiers[0].object if len(modifiers) == 1 else None
    bone_names = {bone.name for bone in armature.data.bones} if armature else set()
    group_names = {group.index: group.name for group in obj.vertex_groups}
    unweighted = 0
    non_normalized = 0
    for vertex in mesh.vertices:
        total = sum(item.weight for item in vertex.groups
                    if group_names.get(item.group) in bone_names)
        if total <= 1.0e-8:
            unweighted += 1
        elif abs(total - 1.0) > 0.002:
            non_normalized += 1
        if not finite_vector(vertex.co):
            fail(errors, name, f"vertex {vertex.index} is non-finite")
            break
    if unweighted:
        fail(errors, name, f"unweighted vertices={unweighted}")
    if non_normalized:
        fail(errors, name, f"non-normalized vertices={non_normalized}")

    return {
        "file": name,
        "style": style,
        "slot": slot,
        "vertices": len(mesh.vertices),
        "polygons": len(mesh.polygons),
        "bones": len(armature.data.bones) if armature else 0,
        "materials": materials,
        "uv_layers": [value.name for value in mesh.uv_layers],
        "roles": {str(role): len(ids) for role, ids in sorted(roles.items())},
        "unweighted_vertices": unweighted,
        "non_normalized_vertices": non_normalized,
        "status": "PASS" if not any(item.startswith(name + ":") for item in errors) else "FAIL",
    }


def main():
    global EXPECTED, STYLES
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if len(args) not in (2, 3):
        raise RuntimeError(
            "usage: blender -b --python validate_ddddd_fbx_exports.py -- SOURCE_DIR REPORT.json [CONFIG.json]")
    source_dir, report_path = args[:2]
    if len(args) == 3:
        with open(args[2], "r", encoding="utf-8") as stream:
            config = json.load(stream)
        counts = config.get("target_counts", {})
        neck = int(counts.get("head_top", 24))
        waist = int(counts.get("top_pants", 72))
        wrist_l = int(counts.get("top_left_arm", counts.get("wrist", 64)))
        wrist_r = int(counts.get("top_right_arm", counts.get("wrist", 64)))
        ankle_l = int(counts.get("pants_left_foot", counts.get("ankle", 64)))
        ankle_r = int(counts.get("pants_right_foot", counts.get("ankle", 64)))
        EXPECTED = {
            "H": {1: neck},
            "T": {2: neck, 3: waist, 5: wrist_l, 7: wrist_r},
            "GL": {6: wrist_l},
            "GR": {8: wrist_r},
            "P": {4: waist, 9: ankle_l, 11: ankle_r},
            "SL": {10: ankle_l},
            "SR": {12: ankle_r},
        }
        STYLES = tuple(item["label"] for item in config["characters"])
    errors = []
    warnings = []
    rows = []
    referenced = set()
    for style in STYLES:
        for slot in EXPECTED:
            filename = f"{style}_{slot}_{LABELS[slot]}.fbx"
            path = os.path.join(source_dir, filename)
            if not os.path.isfile(path):
                fail(errors, f"{style}/{slot}", f"missing {filename}")
                continue
            referenced.add(filename)
            rows.append(inspect_file(path, style, slot, errors, warnings))

    unreferenced = sorted(name for name in os.listdir(source_dir)
                          if name.lower().endswith(".fbx") and name not in referenced)

    report = {
        "source_dir": source_dir,
        "blender_version": ".".join(str(value) for value in bpy.app.version),
        "files_checked": len(rows),
        "status": "PASS" if not errors and len(rows) == 14 else "FAIL",
        "errors": errors,
        "warnings": warnings,
        "material_policy": "Materials are assigned by the Unity DDDDD outfit sets; missing FBX material records are warnings.",
        "unreferenced_fbx": unreferenced,
        "files": rows,
    }
    os.makedirs(os.path.dirname(report_path), exist_ok=True)
    with open(report_path, "w", encoding="utf-8") as stream:
        json.dump(report, stream, ensure_ascii=False, indent=2)
        stream.write("\n")
    print("DDDDD_FBX_ROUNDTRIP_VALIDATION", report["status"])
    print(json.dumps(report, ensure_ascii=False, indent=2))
    if report["status"] != "PASS":
        raise RuntimeError("DDDDD FBX round-trip validation failed")


main()
