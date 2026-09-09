"""Measure the six authored DDDDD seam pairs in the final Blender output."""

import json
import math
import os
import sys

import bpy
from mathutils import Vector


PAIRS = (
    ("H", 1, "T", 2, 24, "neck"),
    ("T", 3, "P", 4, 72, "waist"),
    ("T", 5, "GL", 6, 64, "left_wrist"),
    ("T", 7, "GR", 8, 64, "right_wrist"),
    ("P", 9, "SL", 10, 64, "left_ankle"),
    ("P", 11, "SR", 12, 64, "right_ankle"),
)


def find_part(character, slot):
    prefix = f"{character}_{slot}_"
    matches = [obj for obj in bpy.data.objects
               if obj.type == "MESH" and obj.name.startswith(prefix)]
    if len(matches) != 1:
        raise RuntimeError(f"{character}/{slot}: expected one object, got {len(matches)}")
    return matches[0]


def role_points(obj, role, count):
    mesh = obj.data
    layer = mesh.uv_layers.get("MODSEAM_ID")
    if layer is None:
        raise RuntimeError(f"{obj.name}: missing MODSEAM_ID")
    records = {}
    for polygon in mesh.polygons:
        for loop_index in polygon.loop_indices:
            uv = layer.data[loop_index].uv
            if int(round(uv.x)) != role:
                continue
            seam_id = int(round(uv.y))
            records.setdefault(seam_id, mesh.loops[loop_index].vertex_index)
    if set(records) != set(range(1, count + 1)):
        raise RuntimeError(f"{obj.name}/R{role}: incomplete IDs")
    return [obj.matrix_world @ mesh.vertices[records[index]].co
            for index in range(1, count + 1)]


def center(points):
    return sum(points, Vector()) / len(points)


def distance_stats(source, target, reverse, shift):
    distances = []
    count = len(source)
    for index, point in enumerate(target):
        source_index = (shift - index) % count if reverse else (shift + index) % count
        distances.append((source[source_index] - point).length)
    rms = math.sqrt(sum(value * value for value in distances) / len(distances))
    return rms, max(distances), sum(distances) / len(distances)


def analyze_pair(character, item):
    anchor_slot, anchor_role, moving_slot, moving_role, count, label = item
    anchor = role_points(find_part(character, anchor_slot), anchor_role, count)
    moving = role_points(find_part(character, moving_slot), moving_role, count)
    direct = distance_stats(moving, anchor, False, 0)
    best = None
    best_mapping = None
    for reverse in (False, True):
        for shift in range(count):
            stats = distance_stats(moving, anchor, reverse, shift)
            if best is None or stats[0] < best[0]:
                best = stats
                best_mapping = {"shift": shift, "reverse": reverse}
    return {
        "character": character,
        "seam": label,
        "count": count,
        "anchor": f"{anchor_slot}/R{anchor_role}",
        "moving": f"{moving_slot}/R{moving_role}",
        "center_distance_m": (center(anchor) - center(moving)).length,
        "direct_rms_m": direct[0],
        "direct_max_m": direct[1],
        "best_rms_m": best[0],
        "best_max_m": best[1],
        "best_mean_m": best[2],
        **best_mapping,
    }


def main():
    report_path = None
    if "--" in sys.argv:
        args = sys.argv[sys.argv.index("--") + 1:]
        if args:
            report_path = args[0]
    pairs = [analyze_pair(character, item)
             for character in ("初始", "久经沙场") for item in PAIRS]
    report = {
        "blend": bpy.data.filepath,
        "status": "PASS",
        "pair_count": len(pairs),
        "largest_best_max_m": max(item["best_max_m"] for item in pairs),
        "pairs": pairs,
    }
    text = json.dumps(report, ensure_ascii=False, indent=2)
    print("DDDDD_SEAM_ANALYSIS PASS")
    print(text)
    if report_path:
        os.makedirs(os.path.dirname(report_path), exist_ok=True)
        with open(report_path, "w", encoding="utf-8") as stream:
            stream.write(text + "\n")


main()
