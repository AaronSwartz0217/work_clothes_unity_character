import bpy
import addon_utils
import importlib.util
import json
from pathlib import Path
from mathutils import Vector


PLUGIN = Path(r"C:\Users\Administrator\Desktop\人物\gp用来测试了\04_插件\modular_seam_tool\__init__.py")
OUTPUT_DIR = Path(r"C:\Users\Administrator\Desktop\人物\五槽位换装_20260827\05_七部件实验\插件_v0.8.3_原面细分测试")
OUTPUT_BLEND = OUTPUT_DIR / "七部件_Wrist340_插件v083回归测试.blend"
OUTPUT_REPORT = OUTPUT_DIR / "插件v083回归测试.json"


def load_plugin():
    addon_utils.disable("modular_seam_tool", default_set=False)
    spec = importlib.util.spec_from_file_location("modular_seam_tool_v083_test", PLUGIN, submodule_search_locations=[])
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    module.register()
    return module


def duplicate_object(source, collection, name):
    obj = source.copy()
    obj.data = source.data.copy()
    obj.name = name
    collection.objects.link(obj)
    return obj


def segment_distance(point, start, end):
    delta = end - start
    if delta.length_squared <= 1e-20:
        return (point - start).length
    factor = max(0.0, min(1.0, (point - start).dot(delta) / delta.length_squared))
    return (point - start.lerp(end, factor)).length


def cycle_segments(points):
    return [(points[i], points[(i + 1) % len(points)]) for i in range(len(points))]


def main():
    addon = load_plugin()
    scene = bpy.context.scene
    scene.modseam_seam_source_mode = 'MANUAL_FIRST'
    scene.modseam_wrist_x = 0.34
    scene.modseam_ankle_z = 0.11

    expected = {
        "人_7P_T_上衣": (("手左_上衣", 40), ("手右_上衣", 40)),
        "人_GL_左手套_7P": (("手左_手", 40),),
        "人_GR_右手套_7P": (("手右_手", 40),),
        "人_7P_P_裤子": (("脚踝左_裤子", 64), ("脚踝右_裤子", 64)),
        "人_SL_左鞋_7P": (("脚踝左_鞋子", 64),),
        "人_SR_右鞋_7P": (("脚踝右_鞋子", 64),),
        "久经沙场_7P_T_上衣": (("手左_上衣", 40), ("手右_上衣", 40)),
        "久经沙场_GL_左手套_7P": (("手左_手", 40),),
        "久经沙场_GR_右手套_7P": (("手右_手", 40),),
        "久经沙场_7P_P_裤子": (("脚踝左_裤子", 64), ("脚踝右_裤子", 64)),
        "久经沙场_SL_左鞋_7P": (("脚踝左_鞋子", 64),),
        "久经沙场_SR_右鞋_7P": (("脚踝右_鞋子", 64),),
    }
    authoritative = []
    for object_name, roles in expected.items():
        obj = bpy.data.objects[object_name]
        for role, count in roles:
            order = addon.ordered_group_cycle(obj, role)
            assert len(order) == count, (object_name, role, len(order), count)
            authoritative.append({"object": object_name, "role": role, "count": len(order), "closed": True})

    work = bpy.data.collections.new("MODSEAM_WORK_V083_TEST")
    scene.collection.children.link(work)

    source = bpy.data.objects["久经沙场_7P_T_上衣"]
    stress = duplicate_object(source, work, "TEST_久经沙场_T_左腕40to44")
    old_order = addon.ordered_group_cycle(stress, "手左_上衣")
    old_positions = [stress.data.vertices[index].co.copy() for index in range(len(stress.data.vertices))]
    old_seam_world = addon.world_positions(stress, old_order)
    old_segments = cycle_segments(old_seam_world)
    old_vertices = len(stress.data.vertices)
    old_faces = len(stress.data.polygons)
    old_edges = len(stress.data.edges)
    old_components = len(addon.mesh_components(stress))
    old_uv_layers = len(stress.data.uv_layers)
    source_group, source_order, source_kind = addon.resolve_seam_source(stress, "手左_上衣", scene)
    assert source_kind == "manual"
    stress_result = addon.refine_seam_group_in_place(stress, source_group, "手左_上衣", 44)
    new_order = addon.ordered_group_cycle(stress, stress_result["target_group"])
    new_vertex_indices = sorted(set(new_order) - set(old_order))
    unchanged_error = max((stress.data.vertices[i].co - old_positions[i]).length for i in range(old_vertices))
    inserted_world = addon.world_positions(stress, new_vertex_indices)
    inserted_segment_error = max(min(segment_distance(point, a, b) for a, b in old_segments) for point in inserted_world)
    plane_error = max(abs((stress.matrix_world @ stress.data.vertices[index].co).x - 0.34) for index in new_order)
    armature = addon.deform_armature(stress)
    bone_names = {bone.name for bone in armature.data.bones}
    bone_group_indices = {group.index for group in stress.vertex_groups if group.name in bone_names}
    inserted_bone_sums = [sum(reference.weight for reference in stress.data.vertices[index].groups
        if reference.group in bone_group_indices) for index in new_vertex_indices]
    stress_check = {
        "object": stress.name,
        "source": source_kind,
        "old_vertices": old_vertices,
        "new_vertices": len(stress.data.vertices),
        "vertex_delta": len(stress.data.vertices) - old_vertices,
        "old_edges": old_edges,
        "new_edges": len(stress.data.edges),
        "old_faces": old_faces,
        "new_faces": len(stress.data.polygons),
        "face_delta": len(stress.data.polygons) - old_faces,
        "old_components": old_components,
        "new_components": len(addon.mesh_components(stress)),
        "old_uv_layers": old_uv_layers,
        "new_uv_layers": len(stress.data.uv_layers),
        "final_count": len(new_order),
        "inserted_count": len(new_vertex_indices),
        "maximum_original_vertex_motion_m": unchanged_error,
        "maximum_inserted_point_to_original_edge_m": inserted_segment_error,
        "maximum_wrist_plane_error_m": plane_error,
        "inserted_bone_weight_sum_min": min(inserted_bone_sums),
        "inserted_bone_weight_sum_max": max(inserted_bone_sums),
        "local_face_cuts": len(stress_result["cuts"]),
        "extruded_rings": 0,
    }
    assert stress_check["vertex_delta"] == 4
    assert stress_check["face_delta"] == 4
    assert stress_check["old_components"] == stress_check["new_components"]
    assert stress_check["old_uv_layers"] == stress_check["new_uv_layers"]
    assert stress_check["inserted_count"] == 4
    assert stress_check["maximum_original_vertex_motion_m"] < 1e-10
    assert stress_check["maximum_inserted_point_to_original_edge_m"] < 1e-7
    assert stress_check["maximum_wrist_plane_error_m"] < 1e-7
    assert abs(stress_check["inserted_bone_weight_sum_min"] - 1.0) < 1e-6
    assert abs(stress_check["inserted_bone_weight_sum_max"] - 1.0) < 1e-6

    top = duplicate_object(bpy.data.objects["久经沙场_7P_T_上衣"], work, "TEST_PAIR_久经沙场_T")
    glove = duplicate_object(bpy.data.objects["久经沙场_GL_左手套_7P"], work, "TEST_PAIR_久经沙场_GL")
    role_a, role_b = addon.SEAM_PAIRS["手左"]
    group_a, order_a, kind_a = addon.resolve_seam_source(top, role_a, scene)
    group_b, order_b, kind_b = addon.resolve_seam_source(glove, role_b, scene)
    result_a = addon.refine_seam_group_in_place(top, group_a, role_a, 40)
    result_b = addon.refine_seam_group_in_place(glove, group_b, role_b, 40)
    order_a = addon.ordered_group_cycle(top, result_a["target_group"])
    order_b = addon.ordered_group_cycle(glove, result_b["target_group"])
    points_a = addon.world_positions(top, order_a)
    points_b = addon.world_positions(glove, order_b)
    mapping = addon.best_ring_mapping(points_a, points_b)
    common = [addon.force_standard_pair_plane(scene, "手左", (points_a[i] + points_b[mapping[i]]) * 0.5) for i in range(40)]
    map_a = addon.snap_order_to_targets(top, order_a, common)
    map_b = addon.snap_order_to_targets(glove, order_b, common)
    addon.write_mapped_order(top, order_a, map_a, role_a)
    addon.write_mapped_order(glove, order_b, map_b, role_b)
    final_a = addon.tracked_group_order(top, result_a["target_group"])
    final_b = addon.tracked_group_order(glove, result_b["target_group"])
    final_points_a = addon.world_positions(top, final_a)
    final_points_b = addon.world_positions(glove, final_b)
    pair_error = max((a - b).length for a, b in zip(final_points_a, final_points_b))
    pair_check = {
        "roles": [role_a, role_b],
        "sources": [kind_a, kind_b],
        "counts": [len(final_a), len(final_b)],
        "maximum_pair_error_m": pair_error,
        "topology_delta": {
            "top_vertices": len(top.data.vertices) - len(source.data.vertices),
            "glove_vertices": len(glove.data.vertices) - len(bpy.data.objects["久经沙场_GL_左手套_7P"].data.vertices),
        },
        "extruded_rings": 0,
    }
    assert pair_error < 1e-8
    assert pair_check["topology_delta"] == {"top_vertices": 0, "glove_vertices": 0}

    additional_pair_specs = (
        ("人", "手左", "人_7P_T_上衣", "人_GL_左手套_7P", 40),
        ("人", "手右", "人_7P_T_上衣", "人_GR_右手套_7P", 40),
        ("人", "脚踝左", "人_7P_P_裤子", "人_SL_左鞋_7P", 64),
        ("人", "脚踝右", "人_7P_P_裤子", "人_SR_右鞋_7P", 64),
        ("久经沙场", "手右", "久经沙场_7P_T_上衣", "久经沙场_GR_右手套_7P", 40),
        ("久经沙场", "脚踝左", "久经沙场_7P_P_裤子", "久经沙场_SL_左鞋_7P", 64),
        ("久经沙场", "脚踝右", "久经沙场_7P_P_裤子", "久经沙场_SR_右鞋_7P", 64),
    )
    additional_pairs = []
    for character, pair_key, object_a_name, object_b_name, count in additional_pair_specs:
        original_a = bpy.data.objects[object_a_name]
        original_b = bpy.data.objects[object_b_name]
        object_a = duplicate_object(original_a, work, f"TEST_PAIR_{character}_{pair_key}_A")
        object_b = duplicate_object(original_b, work, f"TEST_PAIR_{character}_{pair_key}_B")
        pair_role_a, pair_role_b = addon.SEAM_PAIRS[pair_key]
        source_a, _old_a, kind_a = addon.resolve_seam_source(object_a, pair_role_a, scene)
        source_b, _old_b, kind_b = addon.resolve_seam_source(object_b, pair_role_b, scene)
        refined_a = addon.refine_seam_group_in_place(object_a, source_a, pair_role_a, count)
        refined_b = addon.refine_seam_group_in_place(object_b, source_b, pair_role_b, count)
        ordered_a = addon.ordered_group_cycle(object_a, refined_a["target_group"])
        ordered_b = addon.ordered_group_cycle(object_b, refined_b["target_group"])
        world_a = addon.world_positions(object_a, ordered_a)
        world_b = addon.world_positions(object_b, ordered_b)
        ring_mapping = addon.best_ring_mapping(world_a, world_b)
        common_points = [addon.force_standard_pair_plane(scene, pair_key, (world_a[i] + world_b[ring_mapping[i]]) * 0.5) for i in range(count)]
        order_map_a = addon.snap_order_to_targets(object_a, ordered_a, common_points)
        order_map_b = addon.snap_order_to_targets(object_b, ordered_b, common_points)
        addon.write_mapped_order(object_a, ordered_a, order_map_a, pair_role_a)
        addon.write_mapped_order(object_b, ordered_b, order_map_b, pair_role_b)
        final_order_a = addon.tracked_group_order(object_a, refined_a["target_group"])
        final_order_b = addon.tracked_group_order(object_b, refined_b["target_group"])
        final_world_a = addon.world_positions(object_a, final_order_a)
        final_world_b = addon.world_positions(object_b, final_order_b)
        maximum = max((a - b).length for a, b in zip(final_world_a, final_world_b))
        item = {
            "character": character,
            "pair": pair_key,
            "roles": [pair_role_a, pair_role_b],
            "sources": [kind_a, kind_b],
            "counts": [len(final_order_a), len(final_order_b)],
            "maximum_pair_error_m": maximum,
            "vertex_deltas": [len(object_a.data.vertices) - len(original_a.data.vertices), len(object_b.data.vertices) - len(original_b.data.vertices)],
            "extruded_rings": 0,
        }
        assert maximum < 1e-8
        assert item["vertex_deltas"] == [0, 0]
        additional_pairs.append(item)

    fallback = duplicate_object(bpy.data.objects["久经沙场_GL_左手套_7P"], work, "TEST_AUTO_FALLBACK_GL")
    fallback.vertex_groups.remove(fallback.vertex_groups["手左_手"])
    fallback_group, fallback_order, fallback_kind = addon.resolve_seam_source(fallback, "手左_手", scene)
    fallback_check = {
        "source": fallback_kind,
        "candidate_group": fallback_group,
        "count": len(fallback_order),
        "formal_group_recreated": fallback.vertex_groups.get("手左_手") is not None,
    }
    assert fallback_kind == "automatic fallback"
    assert fallback_group == "手左_手_自动候选"
    assert len(fallback_order) == 40
    assert not fallback_check["formal_group_recreated"]

    invalid = duplicate_object(bpy.data.objects["久经沙场_7P_T_上衣"], work, "TEST_INVALID_MANUAL_BLOCKS_AUTO")
    valid_indices = addon.group_vertex_indices(invalid, "手左_上衣")
    extra = next(vertex.index for vertex in invalid.data.vertices if vertex.index not in valid_indices)
    invalid.vertex_groups["手左_上衣"].add([extra], 1.0, 'REPLACE')
    invalid_error = ""
    try:
        addon.resolve_seam_source(invalid, "手左_上衣", scene)
    except RuntimeError as exc:
        invalid_error = str(exc)
    invalid_check = {
        "blocked": "manual group exists but is invalid" in invalid_error,
        "error": invalid_error,
        "automatic_candidate_created": invalid.vertex_groups.get("手左_上衣_自动候选") is not None,
    }
    assert invalid_check["blocked"]
    assert not invalid_check["automatic_candidate_created"]

    report = {
        "format": "MODULAR_SEAM_TOOL_V083_REGRESSION",
        "plugin_version": list(addon.bl_info["version"]),
        "source_blend": bpy.data.filepath,
        "rules": {
            "manual_group_first": True,
            "invalid_manual_group_blocks_auto_fallback": True,
            "automatic_candidate_does_not_replace_formal_group": True,
            "point_addition": "split longest existing boundary edge and cut its adjacent existing face",
            "extrusion_used": False,
        },
        "authoritative_wrist_groups": authoritative,
        "stress_40_to_44": stress_check,
        "paired_left_wrist": pair_check,
        "additional_pair_checks": additional_pairs,
        "automatic_fallback": fallback_check,
        "invalid_manual_group": invalid_check,
        "passed": True,
    }
    OUTPUT_DIR.mkdir(parents=True, exist_ok=True)
    OUTPUT_REPORT.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT_BLEND))
    print("MODSEAM_V083_TEST_PASS")
    print(json.dumps(report, ensure_ascii=False))


main()
