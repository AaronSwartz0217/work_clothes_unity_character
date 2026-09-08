bl_info = {
    "name": "Seam Cut & Count Only",
    "author": "Codex",
    "version": (1, 0, 1),
    "blender": (3, 6, 0),
    "location": "3D View > Sidebar > Cut Count",
    "description": "Mark/cut component seams and increase seam point counts without alignment",
    "category": "Mesh",
}

import bpy
import bmesh
import json
from pathlib import Path
from mathutils import Vector


ROLE_ITEMS = (
    ('1', '上中_上（头）', ''), ('2', '上中_中（上衣）', ''),
    ('3', '中下_中（上衣）', ''), ('4', '中下_下（裤子）', ''),
    ('5', '手左_上衣', ''), ('6', '手左_手', ''),
    ('7', '手右_上衣', ''), ('8', '手右_手', ''),
    ('9', '脚踝左_裤子', ''), ('10', '脚踝左_鞋子', ''),
    ('11', '脚踝右_裤子', ''), ('12', '脚踝右_鞋子', ''),
)
ROLE_NAMES = {int(i): label.split('（')[0] for i, label, _ in ROLE_ITEMS}
WORK_PREFIX = "CUTCOUNT_WORK_"
EPSILON = 1.0e-8


def active_mesh(context):
    obj = context.active_object
    if not obj or obj.type != 'MESH':
        raise RuntimeError("请选择一个网格对象")
    return obj


def require_work_copy(obj):
    if not obj.name.startswith(WORK_PREFIX):
        raise RuntimeError("源模型受保护：请先点击“创建工作副本”")


def role_name(scene):
    return ROLE_NAMES[int(scene.cutcount_role)]


def ensure_int_attr(mesh, name):
    attr = mesh.attributes.get(name)
    if attr and (attr.domain != 'POINT' or attr.data_type != 'INT'):
        mesh.attributes.remove(attr); attr = None
    return attr or mesh.attributes.new(name=name, type='INT', domain='POINT')


def group_indices(obj, name):
    group = obj.vertex_groups.get(name)
    if not group:
        return []
    return [v.index for v in obj.data.vertices
            if any(g.group == group.index and g.weight > .5 for g in v.groups)]


def selected_indices(obj):
    if obj.mode != 'EDIT':
        raise RuntimeError("请进入编辑模式并选择一条闭合循环边")
    bm = bmesh.from_edit_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    return [v.index for v in bm.verts if v.select]


def ordered_cycle(obj, indices):
    indices = set(indices)
    if len(indices) < 3:
        raise RuntimeError("接缝至少需要 3 个顶点")
    adjacency = {i: [] for i in indices}
    for edge in obj.data.edges:
        a, b = edge.vertices
        if a in indices and b in indices:
            adjacency[a].append(b); adjacency[b].append(a)
    bad = {i: len(v) for i, v in adjacency.items() if len(v) != 2}
    if bad:
        histogram = {d: sum(1 for n in adjacency.values() if len(n) == d)
                     for d in sorted(set(map(len, adjacency.values())))}
        raise RuntimeError("选择内容不是单一闭合循环边；度数=%s" % histogram)
    start = max(indices, key=lambda i: (obj.data.vertices[i].co.x,
                                         -obj.data.vertices[i].co.y,
                                         obj.data.vertices[i].co.z))
    first = min(adjacency[start], key=lambda i: (obj.data.vertices[i].co.y,
                                                  obj.data.vertices[i].co.z, i))
    order = [start]; previous = start; current = first
    while current != start:
        if current in order:
            raise RuntimeError("接缝包含重复回路")
        order.append(current)
        choices = [i for i in adjacency[current] if i != previous]
        if not choices or len(order) > len(indices):
            raise RuntimeError("接缝遍历失败")
        previous, current = current, choices[0]
    if len(order) != len(indices):
        raise RuntimeError("选择内容包含多个闭合环，请一次只处理一个")
    return order


def set_group_and_ids(obj, name, order, role):
    group = obj.vertex_groups.get(name) or obj.vertex_groups.new(name=name)
    group.remove(range(len(obj.data.vertices)))
    group.add(order, 1.0, 'REPLACE')
    role_attr = ensure_int_attr(obj.data, 'modseam_role')
    order_attr = ensure_int_attr(obj.data, 'modseam_order')
    for item in role_attr.data:
        if item.value == role:
            item.value = 0
    for index, vertex_index in enumerate(order):
        role_attr.data[vertex_index].value = role
        order_attr.data[vertex_index].value = index + 1


def snapshot_positions(mesh):
    return {v.index: v.co.copy() for v in mesh.vertices}


def assert_old_vertices_unchanged(mesh, before):
    moved = []
    for index, co in before.items():
        if index < len(mesh.vertices) and (mesh.vertices[index].co - co).length > EPSILON:
            moved.append(index)
    if moved:
        raise RuntimeError("检测到旧顶点发生位移（前10个）：%s" % moved[:10])


def refine_group(obj, name, role, target):
    source = ordered_cycle(obj, group_indices(obj, name))
    current = len(source)
    if target < current:
        raise RuntimeError("本插件只增加点数：当前 %d，目标 %d" % (current, target))
    if target == current:
        set_group_and_ids(obj, name, source, role)
        return current, current, 0
    before = snapshot_positions(obj.data)
    bm = bmesh.new(); bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table(); bm.edges.ensure_lookup_table()
    seam = {bm.verts[i] for i in source}
    deform = bm.verts.layers.deform.active
    uv_layers = list(bm.loops.layers.uv.values())
    inserted = 0
    try:
        while len(seam) < target:
            candidates = []
            for edge in bm.edges:
                if edge.verts[0] in seam and edge.verts[1] in seam and len(edge.link_faces) == 1:
                    candidates.append((edge.calc_length(), -min(v.index for v in edge.verts), edge))
            if not candidates:
                raise RuntimeError("找不到只有一个邻面的接缝边；请确认选择的是组件开放边界")
            _, _, edge = max(candidates, key=lambda item: (item[0], item[1]))
            a, b = edge.verts; face = edge.link_faces[0]
            # The destination must be on the next interior row.  Connecting to
            # another vertex of the seam would create a chord and break Role/Order.
            opposite = [v for v in face.verts if v not in {a, b} and v not in seam]
            if not opposite:
                raise RuntimeError("接缝邻面没有非接缝内部点，无法安全细分")
            midpoint = (a.co + b.co) * .5
            destination = min(opposite, key=lambda v: ((v.co - midpoint).length, v.index))
            weights = {}
            if deform is not None:
                for gi, weight in a[deform].items(): weights[gi] = weights.get(gi, 0.0) + weight * .5
                for gi, weight in b[deform].items(): weights[gi] = weights.get(gi, 0.0) + weight * .5
            _, new_vertex = bmesh.utils.edge_split(edge, a, .5)
            new_vertex.co = midpoint
            if deform is not None:
                new_vertex[deform].clear()
                for gi, weight in weights.items(): new_vertex[deform][gi] = weight
            for loop in new_vertex.link_loops:
                for layer in uv_layers:
                    loop[layer].uv = (loop.link_loop_prev[layer].uv + loop.link_loop_next[layer].uv) * .5
            neighbours = {v for e in new_vertex.link_edges for v in e.verts if v is not new_vertex}
            if destination not in neighbours:
                # Split the exact adjacent face instead of asking the global
                # connect operator to infer a path across layered garment geometry.
                candidate_faces = [f for f in new_vertex.link_faces if destination in f.verts]
                if candidate_faces:
                    try:
                        bmesh.utils.face_split(candidate_faces[0], new_vertex, destination)
                    except ValueError:
                        result = bmesh.ops.connect_verts(
                            bm, verts=[new_vertex, destination], check_degenerate=True)
                        if not result.get('edges'):
                            raise RuntimeError("无法在原邻面内连接新点")
                else:
                    raise RuntimeError("细分后找不到同时包含新点与目标点的原邻面")
            seam.add(new_vertex); inserted += 1
        bm.verts.index_update(); bm.verts.ensure_lookup_table()
        bm.to_mesh(obj.data)
    finally:
        bm.free()
    obj.data.update()
    assert_old_vertices_unchanged(obj.data, before)
    # Reconstruct from role membership: old indices stay stable; new seam vertices are
    # exactly those connected between two seam vertices after the edge splits.
    # Start from original seam and grow through boundary vertices until target is reached.
    boundary_vertices = set()
    boundary_edges = []
    bm = bmesh.new(); bm.from_mesh(obj.data); bm.verts.ensure_lookup_table()
    for e in bm.edges:
        if len(e.link_faces) == 1:
            pair = tuple(v.index for v in e.verts)
            boundary_vertices.update(pair); boundary_edges.append(pair)
    bm.free()
    # The refined loop is the unique boundary cycle containing the original vertices.
    adjacency = {i: [] for i in boundary_vertices}
    for a, b in boundary_edges:
        if a in adjacency and b in adjacency:
            adjacency[a].append(b); adjacency[b].append(a)
    component = set(); stack = [source[0]]
    while stack:
        i = stack.pop()
        if i in component: continue
        component.add(i); stack.extend(adjacency.get(i, []))
    loop_adjacency = {i: [j for j in adjacency[i] if j in component] for i in component}
    if any(len(items) != 2 for items in loop_adjacency.values()):
        raise RuntimeError("细分后的开放边界不是单一闭合环")
    start = max(component, key=lambda i: (obj.data.vertices[i].co.x,
                                           -obj.data.vertices[i].co.y,
                                           obj.data.vertices[i].co.z))
    first = min(loop_adjacency[start], key=lambda i: (obj.data.vertices[i].co.y,
                                                       obj.data.vertices[i].co.z, i))
    order = [start]; previous = start; current_vertex = first
    while current_vertex != start:
        order.append(current_vertex)
        choices = [i for i in loop_adjacency[current_vertex] if i != previous]
        if not choices or len(order) > len(component):
            raise RuntimeError("细分后的开放边界遍历失败")
        previous, current_vertex = current_vertex, choices[0]
    if len(order) != target:
        raise RuntimeError("细分后点数不一致：%d != %d" % (len(order), target))
    set_group_and_ids(obj, name, order, role)
    return current, target, inserted


class CUTCOUNT_OT_work_copy(bpy.types.Operator):
    bl_idname = 'cutcount.work_copy'; bl_label = '创建工作副本'; bl_options = {'REGISTER', 'UNDO'}
    def execute(self, context):
        try:
            source = active_mesh(context)
            copy = source.copy(); copy.data = source.data.copy(); copy.name = WORK_PREFIX + source.name
            context.collection.objects.link(copy)
            for obj in context.selected_objects: obj.select_set(False)
            copy.select_set(True); context.view_layer.objects.active = copy
            context.scene.cutcount_report = "已创建：%s（源模型未修改）" % copy.name
            return {'FINISHED'}
        except Exception as exc: self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_OT_mark(bpy.types.Operator):
    bl_idname = 'cutcount.mark'; bl_label = '选中边 → 接缝组'; bl_options = {'REGISTER', 'UNDO'}
    def execute(self, context):
        try:
            obj = active_mesh(context); require_work_copy(obj)
            indices = selected_indices(obj)
            bpy.ops.object.mode_set(mode='OBJECT')
            order = ordered_cycle(obj, indices); role = int(context.scene.cutcount_role); name = role_name(context.scene)
            set_group_and_ids(obj, name, order, role)
            bpy.ops.object.mode_set(mode='EDIT')
            context.scene.cutcount_report = "%s：%d 点 / %d 边，闭合有效" % (name, len(order), len(order))
            return {'FINISHED'}
        except Exception as exc:
            if context.active_object and context.active_object.mode == 'OBJECT':
                bpy.ops.object.mode_set(mode='EDIT')
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_OT_refine(bpy.types.Operator):
    bl_idname = 'cutcount.refine'; bl_label = '增加到目标点数'; bl_options = {'REGISTER', 'UNDO'}
    def execute(self, context):
        try:
            obj = active_mesh(context); require_work_copy(obj)
            if obj.mode != 'OBJECT': bpy.ops.object.mode_set(mode='OBJECT')
            role = int(context.scene.cutcount_role); name = role_name(context.scene)
            old, new, added = refine_group(obj, name, role, context.scene.cutcount_target)
            context.scene.cutcount_report = "%s：%d → %d，新增 %d；旧点位移=0" % (name, old, new, added)
            return {'FINISHED'}
        except Exception as exc: self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_OT_cut(bpy.types.Operator):
    bl_idname = 'cutcount.cut'; bl_label = '沿接缝断开并分离'; bl_options = {'REGISTER', 'UNDO'}
    def execute(self, context):
        try:
            obj = active_mesh(context); require_work_copy(obj)
            if obj.mode != 'OBJECT': bpy.ops.object.mode_set(mode='OBJECT')
            name = role_name(context.scene); indices = set(group_indices(obj, name)); ordered_cycle(obj, indices)
            bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='DESELECT'); bpy.ops.object.mode_set(mode='OBJECT')
            for edge in obj.data.edges:
                edge.select = edge.vertices[0] in indices and edge.vertices[1] in indices
            bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.edge_split(); bpy.ops.mesh.separate(type='LOOSE')
            bpy.ops.object.mode_set(mode='OBJECT')
            context.scene.cutcount_report = "已沿 %s 断开并按松散部件分离；未执行对齐/吸附/平滑" % name
            return {'FINISHED'}
        except Exception as exc: self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_OT_validate(bpy.types.Operator):
    bl_idname = 'cutcount.validate'; bl_label = '验证当前接缝'; bl_options = {'REGISTER'}
    def execute(self, context):
        try:
            obj = active_mesh(context)
            if obj.mode != 'OBJECT': bpy.ops.object.mode_set(mode='OBJECT')
            name = role_name(context.scene); order = ordered_cycle(obj, group_indices(obj, name))
            context.scene.cutcount_report = "%s：PASS，%d 点 / %d 边" % (name, len(order), len(order))
            return {'FINISHED'}
        except Exception as exc: self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_OT_export(bpy.types.Operator):
    bl_idname = 'cutcount.export'; bl_label = '写入 UV2 + 导出 JSON'; bl_options = {'REGISTER', 'UNDO'}
    def execute(self, context):
        try:
            obj = active_mesh(context)
            if obj.mode != 'OBJECT': bpy.ops.object.mode_set(mode='OBJECT')
            mesh = obj.data; layer = mesh.uv_layers.get('MODSEAM_ID') or mesh.uv_layers.new(name='MODSEAM_ID')
            for datum in layer.data: datum.uv = (0.0, 0.0)
            groups = []
            for role, name in sorted(ROLE_NAMES.items()):
                indices = group_indices(obj, name)
                if not indices: continue
                order = ordered_cycle(obj, indices); order_map = {v: i + 1 for i, v in enumerate(order)}
                for loop in mesh.loops:
                    if loop.vertex_index in order_map:
                        layer.data[loop.index].uv = (float(role), float(order_map[loop.vertex_index]))
                groups.append({'name': name, 'role': role, 'count': len(order),
                               'order_method': 'closed_edge_cycle',
                               'points': [{'id': i + 1, 'vertex_index_blender': v,
                                           'object_local': list(mesh.vertices[v].co)}
                                          for i, v in enumerate(order)]})
            if not groups: raise RuntimeError("当前对象没有受支持的接缝组")
            data = {'schema': 'SeamGroupManifest', 'schema_version': 2,
                    'producer': 'Seam Cut & Count Only 1.0.1',
                    'alignment_owner': 'Unity', 'object': obj.name, 'mesh': mesh.name,
                    'uv_channel': 'MODSEAM_ID', 'groups': groups}
            path = Path(bpy.path.abspath(context.scene.cutcount_export_path)); path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding='utf-8')
            context.scene.cutcount_report = "已导出 %d 组：%s" % (len(groups), path)
            return {'FINISHED'}
        except Exception as exc: self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_PT_panel(bpy.types.Panel):
    bl_label = '切割与点数（不对齐）'; bl_idname = 'CUTCOUNT_PT_panel'
    bl_space_type = 'VIEW_3D'; bl_region_type = 'UI'; bl_category = 'Cut Count'
    def draw(self, context):
        layout = self.layout
        box = layout.box(); box.label(text='职责边界：Blender 不移动/对齐接缝', icon='INFO')
        box.operator('cutcount.work_copy', icon='DUPLICATE')
        layout.prop(context.scene, 'cutcount_role')
        row = layout.row(align=True); row.operator('cutcount.mark'); row.operator('cutcount.validate')
        layout.prop(context.scene, 'cutcount_target'); layout.operator('cutcount.refine', icon='MOD_SUBSURF')
        layout.operator('cutcount.cut', icon='SCULPTMODE_HLT')
        layout.separator(); layout.prop(context.scene, 'cutcount_export_path'); layout.operator('cutcount.export', icon='EXPORT')
        if context.scene.cutcount_report:
            layout.box().label(text=context.scene.cutcount_report)


CLASSES = (CUTCOUNT_OT_work_copy, CUTCOUNT_OT_mark, CUTCOUNT_OT_refine,
           CUTCOUNT_OT_cut, CUTCOUNT_OT_validate, CUTCOUNT_OT_export, CUTCOUNT_PT_panel)


def register():
    for cls in CLASSES: bpy.utils.register_class(cls)
    bpy.types.Scene.cutcount_role = bpy.props.EnumProperty(name='接缝角色', items=ROLE_ITEMS, default='5')
    bpy.types.Scene.cutcount_target = bpy.props.IntProperty(name='目标点数', default=40, min=3, max=4096)
    bpy.types.Scene.cutcount_export_path = bpy.props.StringProperty(name='接缝清单', default='//character.seamgroups.json', subtype='FILE_PATH')
    bpy.types.Scene.cutcount_report = bpy.props.StringProperty(default='')


def unregister():
    for name in ('cutcount_report', 'cutcount_export_path', 'cutcount_target', 'cutcount_role'):
        if hasattr(bpy.types.Scene, name): delattr(bpy.types.Scene, name)
    for cls in reversed(CLASSES): bpy.utils.unregister_class(cls)


if __name__ == '__main__': register()
