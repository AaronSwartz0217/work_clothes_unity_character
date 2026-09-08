import bpy, bmesh, importlib.util, json, sys
from pathlib import Path

PLUGIN = Path(__file__).parents[2] / '源码与安装包' / 'seam_cut_count_only' / '__init__.py'
OUT = Path(__file__).with_name('切割点数插件_v100_回归测试.json')

spec = importlib.util.spec_from_file_location('seam_cut_count_only_test', str(PLUGIN))
mod = importlib.util.module_from_spec(spec); spec.loader.exec_module(mod)

bpy.ops.object.mode_set(mode='OBJECT') if bpy.context.object and bpy.context.object.mode != 'OBJECT' else None
bpy.ops.object.select_all(action='SELECT'); bpy.ops.object.delete(use_global=False)

# Open cylinder gives a real boundary loop with one adjacent face per seam edge.
bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=1.0, depth=2.0, end_fill_type='NOTHING')
obj = bpy.context.object; obj.name = mod.WORK_PREFIX + 'SyntheticSleeve'
top = [v.index for v in obj.data.vertices if v.co.z > .9]
order = mod.ordered_cycle(obj, top); mod.set_group_and_ids(obj, '手左_上衣', order, 5)
before = {v.index: tuple(v.co) for v in obj.data.vertices}
old, new, added = mod.refine_group(obj, '手左_上衣', 5, 12)
after = {i: tuple(obj.data.vertices[i].co) for i in before}
moved = max(sum((after[i][j]-before[i][j])**2 for j in range(3))**.5 for i in before)
order2 = mod.ordered_cycle(obj, mod.group_indices(obj, '手左_上衣'))

# Manifest/UV smoke test via direct data validation.
role_attr = obj.data.attributes['modseam_role']
order_attr = obj.data.attributes['modseam_order']
role_ok = all(role_attr.data[i].value == 5 for i in order2)
order_ok = sorted(order_attr.data[i].value for i in order2) == list(range(1, 13))

report = {
    'blender': bpy.app.version_string,
    'plugin': '1.0.0', 'source_count': old, 'target_count': new,
    'added_vertices': added, 'final_cycle_count': len(order2),
    'max_old_vertex_displacement': moved,
    'role_attribute_ok': role_ok, 'order_attribute_ok': order_ok,
    'pass': old == 8 and new == 12 and added == 4 and len(order2) == 12 and moved <= 1e-8 and role_ok and order_ok,
}

# Internal loop cut smoke test: three rings of quads, middle ring is split.
verts = [(x, y, z) for z in (-1.0, 0.0, 1.0)
         for x, y in ((1, 0), (0, 1), (-1, 0), (0, -1))]
faces = []
for band in range(2):
    base = band * 4
    for i in range(4): faces.append((base+i, base+(i+1)%4, base+4+(i+1)%4, base+4+i))
mesh = bpy.data.meshes.new('CutSmokeMesh'); mesh.from_pydata(verts, [], faces); mesh.update()
cut_obj = bpy.data.objects.new(mod.WORK_PREFIX + 'CutSmoke', mesh); bpy.context.collection.objects.link(cut_obj)
for o in bpy.context.selected_objects: o.select_set(False)
cut_obj.select_set(True); bpy.context.view_layer.objects.active = cut_obj
middle = [v.index for v in mesh.vertices if abs(v.co.z) < 1e-8]
mod.set_group_and_ids(cut_obj, '中下_中', mod.ordered_cycle(cut_obj, middle), 3)
pre_positions = sorted(tuple(round(c, 8) for c in v.co) for v in mesh.vertices)
mod.register(); bpy.context.scene.cutcount_role = '3'
result = bpy.ops.cutcount.cut()
parts = [o for o in bpy.context.selected_objects if o.type == 'MESH']
post_positions = [tuple(round(c, 8) for c in v.co) for o in parts for v in o.data.vertices]
report['cut_operator_result'] = sorted(result)
report['cut_part_count'] = len(parts)
report['cut_preserved_positions'] = all(p in post_positions for p in pre_positions)
report['pass'] = report['pass'] and result == {'FINISHED'} and len(parts) == 2 and report['cut_preserved_positions']
OUT.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
print('CUTCOUNT_TEST_RESULT=' + json.dumps(report, ensure_ascii=False))
if not report['pass']: raise RuntimeError('Regression test failed')
