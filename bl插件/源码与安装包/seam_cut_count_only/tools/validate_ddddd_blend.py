"""Headless structural validator for the DDDDD seven-part Blender output."""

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


def fail(errors, message):
    errors.append(message)


def validate_object(obj, slot, errors):
    mesh = obj.data
    result = {
        "object": obj.name,
        "slot": slot,
        "vertices": len(mesh.vertices),
        "polygons": len(mesh.polygons),
    }

    if any(not all(math.isfinite(v) for v in vertex.co) for vertex in mesh.vertices):
        fail(errors, f"{obj.name}: non-finite vertex position")

    modifiers = [item for item in obj.modifiers if item.type == "ARMATURE" and item.object]
    if len(modifiers) != 1:
        fail(errors, f"{obj.name}: expected one valid armature modifier, got {len(modifiers)}")
        result["armature"] = None
    else:
        result["armature"] = modifiers[0].object.name

    bone_group_indices = set()
    if modifiers:
        bone_names = {bone.name for bone in modifiers[0].object.data.bones}
        bone_group_indices = {
            group.index for group in obj.vertex_groups if group.name in bone_names
        }
    unweighted = []
    non_normalized = []
    for vertex in mesh.vertices:
        # Seam marker groups deliberately add a weight of 1.0 and are not skinning
        # weights. Only groups whose names match real armature bones belong here.
        weights = [group.weight for group in vertex.groups
                   if group.group in bone_group_indices and group.weight > 1.0e-8]
        total = sum(weights)
        if total <= 1.0e-8:
            unweighted.append(vertex.index)
        elif abs(total - 1.0) > 2.0e-3:
            non_normalized.append((vertex.index, total))
    if unweighted:
        fail(errors, f"{obj.name}: {len(unweighted)} unweighted vertices")
    if non_normalized:
        fail(errors, f"{obj.name}: {len(non_normalized)} non-normalized vertices")
    result["unweighted_vertices"] = len(unweighted)
    result["non_normalized_vertices"] = len(non_normalized)

    layer = mesh.uv_layers.get("MODSEAM_ID")
    if layer is None:
        fail(errors, f"{obj.name}: missing MODSEAM_ID UV layer")
        return result

    by_role = {}
    for polygon in mesh.polygons:
        for loop_index in polygon.loop_indices:
            uv = layer.data[loop_index].uv
            role = int(round(uv.x))
            seam_id = int(round(uv.y))
            if role <= 0 or seam_id <= 0:
                continue
            by_role.setdefault(role, {}).setdefault(seam_id, set()).add(
                mesh.loops[loop_index].vertex_index)

    # MeshEdge has no polygon count in the RNA API, so count edge usage once.
    edge_usage = [0] * len(mesh.edges)
    edge_lookup = {tuple(sorted(edge.vertices)): edge.index for edge in mesh.edges}
    for polygon in mesh.polygons:
        vertices = polygon.vertices
        for index in range(len(vertices)):
            key = tuple(sorted((vertices[index], vertices[(index + 1) % len(vertices)])))
            edge_usage[edge_lookup[key]] += 1
    boundary_vertex_degree = {}
    for edge, usage in zip(mesh.edges, edge_usage):
        if usage != 1:
            continue
        for vertex_index in edge.vertices:
            boundary_vertex_degree[vertex_index] = boundary_vertex_degree.get(vertex_index, 0) + 1

    role_summary = {}
    expected_roles = EXPECTED[slot]
    if set(by_role) != set(expected_roles):
        fail(errors, f"{obj.name}: roles {sorted(by_role)} != {sorted(expected_roles)}")
    for role, count in expected_roles.items():
        ids = by_role.get(role, {})
        if set(ids) != set(range(1, count + 1)):
            fail(errors, f"{obj.name}: role {role} IDs are not 1..{count}")
        duplicate_ids = [seam_id for seam_id, vertices in ids.items() if len(vertices) != 1]
        seam_vertices = {next(iter(vertices)) for vertices in ids.values() if vertices}
        bad_boundary = [index for index in seam_vertices if boundary_vertex_degree.get(index, 0) != 2]
        if duplicate_ids:
            fail(errors, f"{obj.name}: role {role} maps IDs to multiple vertices: {duplicate_ids[:8]}")
        if bad_boundary:
            fail(errors, f"{obj.name}: role {role} has {len(bad_boundary)} non-cycle boundary vertices")
        role_summary[str(role)] = {
            "ids": len(ids),
            "unique_vertices": len(seam_vertices),
            "bad_boundary_degree": len(bad_boundary),
        }
    result["roles"] = role_summary
    return result


def main():
    global EXPECTED
    report_path = None
    characters = ("初始", "久经沙场")
    expected = EXPECTED
    if "--" in sys.argv:
        args = sys.argv[sys.argv.index("--") + 1:]
        if args:
            report_path = args[0]
        if len(args) > 1:
            with open(args[1], "r", encoding="utf-8") as stream:
                config = json.load(stream)
            counts = config.get("target_counts", {})
            neck = int(counts.get("head_top", 24))
            waist = int(counts.get("top_pants", 72))
            wrist_l = int(counts.get("top_left_arm", counts.get("wrist", 64)))
            wrist_r = int(counts.get("top_right_arm", counts.get("wrist", 64)))
            ankle_l = int(counts.get("pants_left_foot", counts.get("ankle", 64)))
            ankle_r = int(counts.get("pants_right_foot", counts.get("ankle", 64)))
            expected = {
                "H": {1: neck},
                "T": {2: neck, 3: waist, 5: wrist_l, 7: wrist_r},
                "GL": {6: wrist_l},
                "GR": {8: wrist_r},
                "P": {4: waist, 9: ankle_l, 11: ankle_r},
                "SL": {10: ankle_l},
                "SR": {12: ankle_r},
            }
            characters = tuple(item["label"] for item in config["characters"])

    EXPECTED = expected

    errors = []
    results = []
    for character in characters:
        for slot in EXPECTED:
            name = f"{character}_{slot}_" 
            matches = [obj for obj in bpy.data.objects if obj.type == "MESH" and obj.name.startswith(name)]
            if len(matches) != 1:
                fail(errors, f"{character}/{slot}: expected one output object, got {len(matches)}")
                continue
            results.append(validate_object(matches[0], slot, errors))

    report = {
        "blend": bpy.data.filepath,
        "blender_version": bpy.app.version_string,
        "objects_checked": len(results),
        "status": "PASS" if not errors else "FAIL",
        "errors": errors,
        "objects": results,
    }
    text = json.dumps(report, ensure_ascii=False, indent=2)
    print("DDDDD_STRUCTURAL_VALIDATION " + report["status"])
    print(text)
    if report_path:
        os.makedirs(os.path.dirname(report_path), exist_ok=True)
        with open(report_path, "w", encoding="utf-8") as stream:
            stream.write(text + "\n")
    if errors:
        raise SystemExit(2)


main()
