import bpy
import bmesh
import importlib.util
import json
import math
import os
from pathlib import Path


PLUGIN = Path(os.environ["CUTCOUNT_PLUGIN"])
REPORT = Path(os.environ["CUTCOUNT_REPORT"])

spec = importlib.util.spec_from_file_location("seam_cut_count_only_audit", PLUGIN)
addon = importlib.util.module_from_spec(spec)
spec.loader.exec_module(addon)


def clear_scene():
    for item in list(bpy.data.objects):
        bpy.data.objects.remove(item, do_unlink=True)


def make_fixture(name, include_chord=False, include_accessory=False):
    segments = 16
    vertices = []
    for z in (-1.0, 0.0, 1.0):
        for index in range(segments):
            angle = math.tau * index / segments
            vertices.append((math.cos(angle), math.sin(angle), z))
    edges = [(segments, segments + segments // 2)] if include_chord else []
    faces = []
    for row in range(2):
        for index in range(segments):
            nxt = (index + 1) % segments
            a = row * segments + index
            b = row * segments + nxt
            c = (row + 1) * segments + nxt
            d = (row + 1) * segments + index
            faces.extend(((a, b, c), (a, c, d)))
    if include_accessory:
        base = len(vertices)
        vertices.extend(((3.0, 0.0, -0.2), (3.2, 0.0, -0.2),
                         (3.1, 0.2, -0.2), (3.1, 0.1, 0.0)))
        faces.extend(((base, base + 1, base + 2),
                      (base, base + 3, base + 1),
                      (base + 1, base + 3, base + 2),
                      (base + 2, base + 3, base)))
    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, edges, faces)
    mesh.update()
    obj = bpy.data.objects.new(addon.WORK_PREFIX + name, mesh)
    bpy.context.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    return obj, list(range(segments, segments * 2))


def select_only_cycle_edges(obj, order):
    wanted = addon.cycle_edge_keys(order)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode='EDIT')
    bm = bmesh.from_edit_mesh(obj.data)
    bm.edges.ensure_lookup_table()
    for edge in bm.edges:
        edge.select = tuple(sorted(vertex.index for vertex in edge.verts)) in wanted
    bmesh.update_edit_mesh(obj.data)


clear_scene()
obj, source = make_fixture("ExactSelectedEdges", include_chord=True)
select_only_cycle_edges(obj, source)
selected_order = addon.selected_edge_cycle(obj)
assert set(selected_order) == set(source)
assert len(selected_order) == 16

clear_scene()
obj, source = make_fixture("InternalLoopRetopology")
addon.set_group_and_ids(obj, "手左_上衣", source, 5)
deform = obj.vertex_groups.new(name="mixamorig:LeftHand")
deform.add(list(range(len(obj.data.vertices))), 1.0, 'REPLACE')
uv = obj.data.uv_layers.new(name="UVMap")
for loop in obj.data.loops:
    co = obj.data.vertices[loop.vertex_index].co
    uv.data[loop.index].uv = ((co.x + 1.0) * 0.5, (co.z + 1.0) * 0.5)

before = {vertex.index: vertex.co.copy() for vertex in obj.data.vertices}
old, new, added = addon.refine_group(obj, "手左_上衣", 5, 64)
stored_order = addon.stored_cycle(obj, "手左_上衣", 5)
maximum_old_move = max((obj.data.vertices[index].co - position).length
                       for index, position in before.items())
maximum_uv_error = 0.0
for loop in obj.data.loops:
    co = obj.data.vertices[loop.vertex_index].co
    expected = ((co.x + 1.0) * 0.5, (co.z + 1.0) * 0.5)
    actual = obj.data.uv_layers["UVMap"].data[loop.index].uv
    maximum_uv_error = max(maximum_uv_error,
                           abs(actual.x - expected[0]), abs(actual.y - expected[1]))
deform_index = obj.vertex_groups["mixamorig:LeftHand"].index
weights = [sum(item.weight for item in vertex.groups if item.group == deform_index)
           for vertex in obj.data.vertices]
assert (old, new, added) == (16, 64, 48)
assert len(stored_order) == 64
assert maximum_old_move <= addon.EPSILON
assert maximum_uv_error <= 1.0e-6, maximum_uv_error
assert all(abs(value - 1.0) <= 1.0e-6 for value in weights)

shape_obj = obj.copy()
shape_obj.data = obj.data.copy()
bpy.context.collection.objects.link(shape_obj)
bpy.context.view_layer.objects.active = shape_obj
shape_obj.shape_key_add(name="Basis")
shape_key_rejected = False
try:
    addon.require_topology_editable(shape_obj)
except RuntimeError:
    shape_key_rejected = True
assert shape_key_rejected
bpy.data.objects.remove(shape_obj, do_unlink=True)

bpy.context.view_layer.objects.active = obj
obj.select_set(True)
addon.register()
bpy.context.scene.cutcount_role = '5'
bpy.context.scene.cutcount_auto_separate = True
result = bpy.ops.cutcount.cut()
assert result == {'FINISHED'}
parts = [item for item in bpy.context.scene.objects if item.type == 'MESH']
assert len(parts) == 2, len(parts)
part_counts = sorted(len(addon.group_indices(item, "手左_上衣")) for item in parts)
assert part_counts == [64, 64], part_counts
assert all(len(addon.stored_cycle(item, "手左_上衣", 5)) == 64 for item in parts)
export_counts = []
for index, item in enumerate(parts):
    bpy.context.view_layer.objects.active = item
    item.select_set(True)
    export_path = REPORT.parent / ("cutcount_v111_part_%d.json" % index)
    bpy.context.scene.cutcount_export_path = str(export_path)
    export_result = bpy.ops.cutcount.export()
    assert export_result == {'FINISHED'}
    exported = json.loads(export_path.read_text(encoding="utf-8"))
    expected_producer = "Seam Cut & Count Only " + ".".join(
        str(value) for value in addon.bl_info["version"])
    assert exported["producer"] == expected_producer
    role_five = [group for group in exported["groups"] if group["role"] == 5]
    assert len(role_five) == 1 and role_five[0]["count"] == 64
    assert item.data.uv_layers.get("MODSEAM_ID") is not None
    assert list(item.data.uv_layers).index(item.data.uv_layers["MODSEAM_ID"]) == 1
    assert exported["uv_channel_index"] == 1
    export_counts.append(role_five[0]["count"])

clear_scene()
accessory_obj, accessory_source = make_fixture("AccessorySafety", include_accessory=True)
addon.set_group_and_ids(accessory_obj, "手左_上衣", accessory_source, 5)
region_count = addon.face_region_count_after_cycle_cut(accessory_obj.data, accessory_source)
assert region_count == 3, region_count
bpy.context.view_layer.objects.active = accessory_obj
accessory_obj.select_set(True)
bpy.context.scene.cutcount_role = '5'
bpy.context.scene.cutcount_auto_separate = True
accessory_rejected = False
try:
    accessory_result = bpy.ops.cutcount.cut()
    accessory_rejected = accessory_result == {'CANCELLED'}
except RuntimeError as exc:
    accessory_rejected = "3 个面区域" in str(exc)
assert accessory_rejected

data = {
    "plugin_version": list(addon.bl_info["version"]),
    "exact_selected_edges_ignore_unselected_chord": True,
    "source_count": old,
    "target_count": new,
    "inserted": added,
    "old_vertex_maximum_move": maximum_old_move,
    "maximum_uv_interpolation_error": maximum_uv_error,
    "deform_weights_preserved": True,
    "stored_cycle_count": len(stored_order),
    "shape_key_safely_rejected": shape_key_rejected,
    "separated_mesh_count": len(parts),
    "seam_count_per_side": part_counts,
    "json_export_count_per_side": export_counts,
    "modseam_uv_channel_index": 1,
    "accessory_region_count_detected": region_count,
    "unsafe_accessory_auto_separation_rejected": accessory_rejected,
    "result": "PASS",
}
REPORT.parent.mkdir(parents=True, exist_ok=True)
REPORT.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
print("CUTCOUNT_AUDIT_PASS", json.dumps(data, ensure_ascii=False))
