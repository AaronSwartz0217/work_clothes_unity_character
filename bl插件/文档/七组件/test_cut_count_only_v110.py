import bpy
import importlib.util
import json
import os
from pathlib import Path

PLUGIN = Path(os.environ["CUTCOUNT_PLUGIN"])
REPORT = Path(os.environ["CUTCOUNT_REPORT"])

spec = importlib.util.spec_from_file_location("seam_cut_count_only_v110", PLUGIN)
addon = importlib.util.module_from_spec(spec)
spec.loader.exec_module(addon)

for obj in list(bpy.data.objects):
    bpy.data.objects.remove(obj, do_unlink=True)

# Three 16-point rings form an open quad cylinder. The middle ring is a true
# internal closed edge loop: every seam edge has two adjacent faces.
segments = 16
vertices = []
for z in (-1.0, 0.0, 1.0):
    for index in range(segments):
        import math
        angle = math.tau * index / segments
        vertices.append((math.cos(angle), math.sin(angle), z))
faces = []
for row in range(2):
    for index in range(segments):
        nxt = (index + 1) % segments
        a = row * segments + index
        b = row * segments + nxt
        c = (row + 1) * segments + nxt
        d = (row + 1) * segments + index
        faces.append((a, b, c))
        faces.append((a, c, d))
mesh = bpy.data.meshes.new("InternalLoopFixtureMesh")
mesh.from_pydata(vertices, [], faces)
mesh.update()
obj = bpy.data.objects.new(addon.WORK_PREFIX + "InternalLoopFixture", mesh)
bpy.context.collection.objects.link(obj)
bpy.context.view_layer.objects.active = obj
obj.select_set(True)

group = obj.vertex_groups.new(name="手左_上衣")
source = list(range(segments, segments * 2))
group.add(source, 1.0, 'REPLACE')
deform = obj.vertex_groups.new(name="mixamorig:LeftHand")
deform.add(list(range(len(mesh.vertices))), 1.0, 'REPLACE')
uv = mesh.uv_layers.new(name="UVMap")
for loop in mesh.loops:
    co = mesh.vertices[loop.vertex_index].co
    uv.data[loop.index].uv = ((co.x + 1.0) * 0.5, (co.z + 1.0) * 0.5)
before = {vertex.index: vertex.co.copy() for vertex in mesh.vertices}
old, new, added = addon.refine_group(obj, "手左_上衣", 5, 64)
order = addon.ordered_cycle(obj, addon.group_indices(obj, "手左_上衣"))
maximum_old_move = max((obj.data.vertices[index].co - position).length
                       for index, position in before.items())
assert (old, new, added) == (16, 64, 48)
assert len(order) == 64
assert maximum_old_move <= addon.EPSILON
deform_index = obj.vertex_groups["mixamorig:LeftHand"].index
weights = [sum(item.weight for item in vertex.groups if item.group == deform_index)
           for vertex in obj.data.vertices]
assert all(abs(value - 1.0) <= 1.0e-6 for value in weights)
assert all(abs(value.uv.x) < 1.0e6 and abs(value.uv.y) < 1.0e6
           for value in obj.data.uv_layers["UVMap"].data)

addon.register()
bpy.context.scene.cutcount_role = '5'
result = bpy.ops.cutcount.cut()
assert result == {'FINISHED'}
parts = [item for item in bpy.context.scene.objects if item.type == 'MESH']
assert len(parts) == 2, len(parts)
part_counts = sorted(len(addon.group_indices(item, "手左_上衣")) for item in parts)
assert part_counts == [64, 64], part_counts

data = {
    "plugin_version": list(addon.bl_info["version"]),
    "fixture": "internal closed triangulated loop with UV and deform weights",
    "source_count": old,
    "target_count": new,
    "inserted": added,
    "old_vertex_maximum_move": maximum_old_move,
    "weights_normalized": True,
    "uv_finite": True,
    "separated_mesh_count": len(parts),
    "seam_count_per_side": part_counts,
    "result": "PASS",
}
REPORT.parent.mkdir(parents=True, exist_ok=True)
REPORT.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
print("CUTCOUNT_V110_PASS", json.dumps(data, ensure_ascii=False))
