"""Offline approximation of DDDDD source-BindPose to initial-skeleton mapping."""

import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector


CHARACTERS = ("初始", "久经沙场")
PAIRS = (
    ("H", 1, "T", 2, 24, "neck"),
    ("T", 3, "P", 4, 72, "waist"),
    ("T", 5, "GL", 6, 64, "left_wrist"),
    ("T", 7, "GR", 8, 64, "right_wrist"),
    ("P", 9, "SL", 10, 64, "left_ankle"),
    ("P", 11, "SR", 12, 64, "right_ankle"),
)


def normalize_bone_name(name):
    name = name.lower().replace("mixamorig:", "")
    return "".join(character for character in name if character.isalnum())


def armature_for(obj):
    modifiers = [item for item in obj.modifiers
                 if item.type == "ARMATURE" and item.object]
    if len(modifiers) != 1:
        raise RuntimeError(f"{obj.name}: expected one armature")
    return modifiers[0].object


def find_part(character, slot):
    prefix = f"{character}_{slot}_"
    matches = [obj for obj in bpy.data.objects
               if obj.type == "MESH" and obj.name.startswith(prefix)]
    if len(matches) != 1:
        raise RuntimeError(f"{character}/{slot}: expected one part, got {len(matches)}")
    return matches[0]


def role_vertices(obj, role, count):
    mesh = obj.data
    layer = mesh.uv_layers.get("MODSEAM_ID")
    records = {}
    for loop in mesh.loops:
        uv = layer.data[loop.index].uv
        if int(round(uv.x)) == role:
            records.setdefault(int(round(uv.y)), loop.vertex_index)
    if set(records) != set(range(1, count + 1)):
        raise RuntimeError(f"{obj.name}/R{role}: incomplete IDs")
    return [records[index] for index in range(1, count + 1)]


def bone_world_matrices(armature):
    return {
        normalize_bone_name(bone.name): armature.matrix_world @ bone.matrix_local
        for bone in armature.data.bones
    }


def canonical_point(obj, vertex_index, target_bones):
    source_armature = armature_for(obj)
    source_bones = bone_world_matrices(source_armature)
    source = obj.matrix_world @ obj.data.vertices[vertex_index].co
    group_by_index = {group.index: group.name for group in obj.vertex_groups}
    weighted = Vector()
    total = 0.0
    for item in obj.data.vertices[vertex_index].groups:
        if item.weight <= 1.0e-8:
            continue
        name = normalize_bone_name(group_by_index[item.group])
        if name not in source_bones or name not in target_bones:
            continue
        correction = target_bones[name] @ source_bones[name].inverted()
        weighted += (correction @ source) * item.weight
        total += item.weight
    if total <= 1.0e-8:
        raise RuntimeError(f"{obj.name}/v{vertex_index}: no mapped skin weights")
    return weighted / total


def canonical_ring(character, slot, role, count, target_bones):
    obj = find_part(character, slot)
    return [canonical_point(obj, index, target_bones)
            for index in role_vertices(obj, role, count)]


def distance_stats(source, target, reverse, shift):
    distances = []
    count = len(source)
    for index, point in enumerate(target):
        source_index = (shift - index) % count if reverse else (shift + index) % count
        distances.append((source[source_index] - point).length)
    return {
        "rms_m": math.sqrt(sum(value * value for value in distances) / count),
        "max_m": max(distances),
        "mean_m": sum(distances) / count,
    }


def best_mapping(source, target):
    best = None
    for reverse in (False, True):
        for shift in range(len(source)):
            stats = distance_stats(source, target, reverse, shift)
            if best is None or stats["rms_m"] < best["rms_m"]:
                best = {**stats, "shift": shift, "reverse": reverse}
    return best


def ring_plane_normal(points):
    center = sum(points, Vector()) / len(points)
    normal = Vector()
    for index, point in enumerate(points):
        normal += (point - center).cross(points[(index + 1) % len(points)] - center)
    return Vector() if normal.length_squared < 1.0e-10 else normal.normalized()


def ring_frame(points):
    center = sum(points, Vector()) / len(points)
    radial = points[0] - center
    if radial.length_squared < 1.0e-10:
        radial = max((point - center for point in points), key=lambda value: value.length_squared)
    forward = ring_plane_normal(points)
    if forward.length_squared < 1.0e-10:
        return Quaternion()
    upward = radial - forward * radial.dot(forward)
    if upward.length_squared < 1.0e-10:
        return Quaternion()
    upward.normalize()
    right = upward.cross(forward).normalized()
    upward = forward.cross(right).normalized()
    # Unity Quaternion.LookRotation uses right/up/forward as matrix columns.
    return Matrix((
        (right.x, upward.x, forward.x),
        (right.y, upward.y, forward.y),
        (right.z, upward.z, forward.z),
    )).to_quaternion()


def clamp_rotation(rotation, maximum_degrees=25.0):
    rotation.normalize()
    if rotation.w < 0.0:
        rotation = Quaternion((-rotation.w, -rotation.x, -rotation.y, -rotation.z))
    angle = math.degrees(rotation.angle)
    if angle <= maximum_degrees or angle < 1.0e-8:
        return rotation
    return Quaternion().slerp(rotation, maximum_degrees / angle)


def unity_correspondence_score(source, target):
    source_center = sum(source, Vector()) / len(source)
    target_center = sum(target, Vector()) / len(target)
    rotation = clamp_rotation(ring_frame(target) @ ring_frame(source).inverted())
    squared = 0.0
    radius_squared = 0.0
    for source_point, target_point in zip(source, target):
        aligned = rotation @ (source_point - source_center)
        expected = target_point - target_center
        squared += (aligned - expected).length_squared
        radius_squared += expected.length_squared
    return math.sqrt(squared / len(source)) / max(
        1.0e-6, math.sqrt(radius_squared / len(target)))


def unity_best_mapping(source, target):
    direct = unity_correspondence_score(source, target)
    best_score = direct
    best_shift = 0
    best_reverse = False
    count = len(source)
    for reverse in (False, True):
        for shift in range(count):
            candidate = [source[(shift - index) % count] if reverse
                         else source[(shift + index) % count]
                         for index in range(count)]
            score = unity_correspondence_score(candidate, target)
            if score + 1.0e-8 >= best_score:
                continue
            best_score = score
            best_shift = shift
            best_reverse = reverse
    applied = (best_shift != 0 or best_reverse) and direct > 1.0e-8 and best_score <= direct * 0.85
    selected_shift = best_shift if applied else 0
    selected_reverse = best_reverse if applied else False
    return {
        "direct_score": direct,
        "best_score": best_score,
        "improvement_ratio": 0.0 if direct <= 1.0e-12 else best_score / direct,
        "shift": best_shift,
        "reverse": best_reverse,
        "applied": applied,
        "selected_distance": distance_stats(
            source, target, selected_reverse, selected_shift),
    }


def main():
    report_path = None
    if "--" in sys.argv:
        args = sys.argv[sys.argv.index("--") + 1:]
        if args:
            report_path = args[0]

    target_armature = bpy.data.objects.get("初始绑定")
    if target_armature is None:
        raise RuntimeError("missing initial target armature")
    target_bones = bone_world_matrices(target_armature)

    rows = []
    cache = {}
    for anchor_slot, anchor_role, moving_slot, moving_role, count, seam in PAIRS:
        for anchor_style in CHARACTERS:
            for moving_style in CHARACTERS:
                anchor_key = (anchor_style, anchor_slot, anchor_role, count)
                moving_key = (moving_style, moving_slot, moving_role, count)
                if anchor_key not in cache:
                    cache[anchor_key] = canonical_ring(*anchor_key, target_bones)
                if moving_key not in cache:
                    cache[moving_key] = canonical_ring(*moving_key, target_bones)
                anchor = cache[anchor_key]
                moving = cache[moving_key]
                anchor_center = sum(anchor, Vector()) / count
                moving_center = sum(moving, Vector()) / count
                rows.append({
                    "seam": seam,
                    "anchor_style": anchor_style,
                    "moving_style": moving_style,
                    "count": count,
                    "center_distance_m": (anchor_center - moving_center).length,
                    "direct": distance_stats(moving, anchor, False, 0),
                    "best_cyclic": best_mapping(moving, anchor),
                    "unity_correspondence": unity_best_mapping(moving, anchor),
                })

    report = {
        "blend": bpy.data.filepath,
        "method": "weighted targetBoneRest * inverse(sourceBoneRest)",
        "target_skeleton": target_armature.name,
        "pairings": len(rows),
        "largest_best_max_m": max(row["best_cyclic"]["max_m"] for row in rows),
        "largest_unity_selected_max_m": max(
            row["unity_correspondence"]["selected_distance"]["max_m"]
            for row in rows),
        "unity_correspondence_remaps": sum(
            1 for row in rows if row["unity_correspondence"]["applied"]),
        "rows": rows,
    }
    text = json.dumps(report, ensure_ascii=False, indent=2)
    print("DDDDD_CANONICAL_SEAM_ANALYSIS PASS")
    print(text)
    if report_path:
        os.makedirs(os.path.dirname(report_path), exist_ok=True)
        with open(report_path, "w", encoding="utf-8") as stream:
            stream.write(text + "\n")


main()
