bl_info = {
    "name": "Seam Cut & Count Only",
    "author": "Codex",
    "version": (2, 0, 1),
    "blender": (3, 6, 0),
    "location": "3D View > Sidebar > Cut Count",
    "description": "Retopologize a selected real edge loop to a target count, then split without alignment",
    "category": "Mesh",
}

import bpy
import bmesh
import json
from pathlib import Path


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
STANDARD_TARGETS = {
    1: 24, 2: 24,
    3: 72, 4: 72,
    5: 64, 6: 64, 7: 64, 8: 64,
    9: 64, 10: 64, 11: 64, 12: 64,
}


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


def standard_target_for_role(role):
    return STANDARD_TARGETS[int(role)]


def ensure_int_attr(mesh, name):
    attr = mesh.attributes.get(name)
    if attr and (attr.domain != 'POINT' or attr.data_type != 'INT'):
        mesh.attributes.remove(attr); attr = None
    return attr or mesh.attributes.new(name=name, type='INT', domain='POINT')


def ensure_modseam_uv2(mesh):
    """Return MODSEAM_ID only when it is guaranteed to be Unity UV2 (index 1)."""
    layer = mesh.uv_layers.get('MODSEAM_ID')
    if layer:
        index = list(mesh.uv_layers).index(layer)
        if index != 1:
            raise RuntimeError(
                "MODSEAM_ID 当前位于 UV%d，不是 Unity UV2；为保护原 UV，插件不会自动重排" %
                (index + 1))
        return layer
    if len(mesh.uv_layers) == 0:
        raise RuntimeError("模型没有基础材质 UV；请先保留/创建 UV1，再导出接缝 UV2")
    if len(mesh.uv_layers) > 1:
        raise RuntimeError(
            "模型已有 %d 个 UV 层且没有 MODSEAM_ID；无法在不覆盖数据时保证新层是 UV2" %
            len(mesh.uv_layers))
    layer = mesh.uv_layers.new(name='MODSEAM_ID')
    if list(mesh.uv_layers).index(layer) != 1:
        raise RuntimeError("创建 MODSEAM_ID 后未处于 UV2，已停止导出")
    return layer


def group_indices(obj, name):
    group = obj.vertex_groups.get(name)
    if not group:
        return []
    return [v.index for v in obj.data.vertices
            if any(g.group == group.index and g.weight > .5 for g in v.groups)]


def cycle_from_adjacency(obj, adjacency):
    indices = set(adjacency)
    if len(indices) < 3:
        raise RuntimeError("接缝至少需要 3 个顶点")
    bad = {index: len(neighbours) for index, neighbours in adjacency.items()
           if len(neighbours) != 2}
    if bad:
        histogram = {degree: sum(1 for neighbours in adjacency.values()
                                 if len(neighbours) == degree)
                     for degree in sorted(set(map(len, adjacency.values())))}
        raise RuntimeError("选择内容不是单一闭合循环边；度数=%s" % histogram)
    start = max(indices, key=lambda index: (obj.data.vertices[index].co.x,
                                             -obj.data.vertices[index].co.y,
                                             obj.data.vertices[index].co.z))
    first = min(adjacency[start], key=lambda index: (obj.data.vertices[index].co.y,
                                                      obj.data.vertices[index].co.z,
                                                      index))
    order = [start]
    previous = start
    current = first
    while current != start:
        if current in order:
            raise RuntimeError("接缝包含重复回路")
        order.append(current)
        choices = [index for index in adjacency[current] if index != previous]
        if not choices or len(order) > len(indices):
            raise RuntimeError("接缝遍历失败")
        previous, current = current, choices[0]
    if len(order) != len(indices):
        raise RuntimeError("选择内容包含多个闭合环，请一次只处理一个")
    return order


def selected_edge_cycle(obj):
    if obj.mode != 'EDIT':
        raise RuntimeError("请进入编辑模式并选择一条闭合循环边")
    bm = bmesh.from_edit_mesh(obj.data)
    bm.verts.ensure_lookup_table(); bm.edges.ensure_lookup_table()
    edges = [edge for edge in bm.edges if edge.select]
    if len(edges) < 3:
        raise RuntimeError("请至少选择 3 条真实网格边；仅选择顶点不算接缝环")
    adjacency = {}
    for edge in edges:
        a, b = (vertex.index for vertex in edge.verts)
        adjacency.setdefault(a, []).append(b)
        adjacency.setdefault(b, []).append(a)
    return cycle_from_adjacency(obj, adjacency)


def ordered_cycle(obj, indices):
    indices = set(indices)
    adjacency = {i: [] for i in indices}
    for edge in obj.data.edges:
        a, b = edge.vertices
        if a in indices and b in indices:
            adjacency[a].append(b); adjacency[b].append(a)
    return cycle_from_adjacency(obj, adjacency)


def cycle_edge_keys(order):
    return {tuple(sorted((order[index], order[(index + 1) % len(order)])))
            for index in range(len(order))}


def validate_ordered_cycle(obj, order):
    mesh_edges = {tuple(sorted(edge.vertices)) for edge in obj.data.edges}
    missing = sorted(cycle_edge_keys(order) - mesh_edges)
    if missing:
        raise RuntimeError("接缝顺序中有 %d 条边已不存在" % len(missing))
    return order


def stored_cycle(obj, name, role):
    indices = set(group_indices(obj, name))
    if not indices:
        raise RuntimeError("找不到接缝顶点组：%s" % name)
    role_attr = obj.data.attributes.get('modseam_role')
    order_attr = obj.data.attributes.get('modseam_order')
    if role_attr and order_attr and role_attr.domain == 'POINT' and order_attr.domain == 'POINT':
        records = [(order_attr.data[index].value, index) for index in indices
                   if role_attr.data[index].value == role and order_attr.data[index].value > 0]
        if len(records) == len(indices):
            records.sort()
            if [item[0] for item in records] == list(range(1, len(indices) + 1)):
                return validate_ordered_cycle(obj, [item[1] for item in records])
    # Compatibility path for vertex groups created manually or by v1.1.0.
    return ordered_cycle(obj, indices)


def require_topology_editable(obj):
    if obj.data.shape_keys and obj.data.shape_keys.key_blocks:
        raise RuntimeError("网格包含 Shape Key；补点/切割会破坏形态数据，请先在副本中应用或移除 Shape Key")


def set_group_and_ids(obj, name, order, role):
    group = obj.vertex_groups.get(name) or obj.vertex_groups.new(name=name)
    group.remove(range(len(obj.data.vertices)))
    group.add(order, 1.0, 'REPLACE')
    role_attr = ensure_int_attr(obj.data, 'modseam_role')
    order_attr = ensure_int_attr(obj.data, 'modseam_order')
    for vertex_index, item in enumerate(role_attr.data):
        if item.value == role:
            item.value = 0
            order_attr.data[vertex_index].value = 0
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


def face_region_count_after_cycle_cut(mesh, order):
    """Count face regions when traversal across the exact seam edges is disabled."""
    if not mesh.polygons:
        raise RuntimeError("网格没有可切割的面")
    seam_edges = cycle_edge_keys(order)
    edge_faces = {}
    for polygon in mesh.polygons:
        for edge_key in polygon.edge_keys:
            edge_faces.setdefault(tuple(sorted(edge_key)), []).append(polygon.index)
    adjacency = {polygon.index: set() for polygon in mesh.polygons}
    for edge_key, faces in edge_faces.items():
        if edge_key in seam_edges:
            continue
        for face_index in faces:
            adjacency[face_index].update(other for other in faces if other != face_index)
    regions = 0
    unseen = set(adjacency)
    while unseen:
        regions += 1
        stack = [unseen.pop()]
        while stack:
            current = stack.pop()
            neighbours = adjacency[current] & unseen
            unseen.difference_update(neighbours)
            stack.extend(neighbours)
    return regions


def refine_group(obj, name, role, target):
    require_topology_editable(obj)
    source = stored_cycle(obj, name, role)
    current = len(source)
    if target < current:
        raise RuntimeError("本插件只增加点数：当前 %d，目标 %d" % (current, target))
    if target == current:
        set_group_and_ids(obj, name, source, role)
        return current, current, 0
    before = snapshot_positions(obj.data)
    bm = bmesh.new(); bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table(); bm.edges.ensure_lookup_table()
    seam_order = [bm.verts[index] for index in source]
    deform = bm.verts.layers.deform.active
    uv_layers = list(bm.loops.layers.uv.values())
    inserted = 0
    try:
        while len(seam_order) < target:
            candidates = []
            for index, a in enumerate(seam_order):
                b = seam_order[(index + 1) % len(seam_order)]
                edge = bm.edges.get((a, b))
                if edge is None:
                    raise RuntimeError("记录的接缝边已不存在")
                if len(edge.link_faces) not in (1, 2):
                    raise RuntimeError("接缝边必须具有 1 个或 2 个邻面，实际为 %d" % len(edge.link_faces))
                candidates.append((edge.calc_length(), -min(a.index, b.index), index, edge))
            if not candidates:
                raise RuntimeError("找不到有效接缝边；要求每条边具有 1 个或 2 个邻面")
            _, _, insert_after, edge = max(candidates, key=lambda item: (item[0], item[1]))
            a, b = edge.verts
            # Record one destination on every side before splitting the edge. For an
            # internal loop this produces two local cuts, one into each adjacent face.
            destinations = []
            midpoint = (a.co + b.co) * .5
            for face in list(edge.link_faces):
                opposite = [v for v in face.verts if v not in {a, b} and v not in seam_order]
                if not opposite:
                    # A boundary cap may be made entirely from vertices of the
                    # selected seam loop. Splitting its boundary edge is still
                    # valid: BMesh preserves the face as an n-gon, and no
                    # additional inward connection is required. Most importantly,
                    # no existing vertex is moved.
                    continue
                destinations.append(min(opposite,
                    key=lambda v: ((v.co - midpoint).length, v.index)))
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
            for destination in destinations:
                neighbours = {v for e in new_vertex.link_edges for v in e.verts
                              if v is not new_vertex}
                if destination in neighbours:
                    continue
                # Split the exact original-side face. This works for both an open
                # boundary (one side) and an internal selected loop (two sides).
                candidate_faces = [f for f in new_vertex.link_faces if destination in f.verts]
                if not candidate_faces:
                    raise RuntimeError("细分后找不到接缝一侧的原邻面")
                try:
                    bmesh.utils.face_split(candidate_faces[0], new_vertex, destination)
                except ValueError:
                    result = bmesh.ops.connect_verts(
                        bm, verts=[new_vertex, destination], check_degenerate=True)
                    if not result.get('edges'):
                        raise RuntimeError("无法在原邻面内连接新点")
            seam_order.insert(insert_after + 1, new_vertex)
            inserted += 1
        bm.verts.index_update(); bm.verts.ensure_lookup_table()
        refined_indices = [vertex.index for vertex in seam_order]
        bm.to_mesh(obj.data)
    finally:
        bm.free()
    obj.data.update()
    assert_old_vertices_unchanged(obj.data, before)
    # Keep the exact selected edge order. This prevents unselected diagonals between
    # seam vertices from changing which edges are refined or cut.
    order = validate_ordered_cycle(obj, refined_indices)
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
            order = selected_edge_cycle(obj)
            bpy.ops.object.mode_set(mode='OBJECT')
            role = int(context.scene.cutcount_role); name = role_name(context.scene)
            set_group_and_ids(obj, name, order, role)
            bpy.ops.object.mode_set(mode='EDIT')
            context.scene.cutcount_report = "%s：%d 点 / %d 边，闭合有效" % (name, len(order), len(order))
            return {'FINISHED'}
        except Exception as exc:
            if context.active_object and context.active_object.mode == 'OBJECT':
                bpy.ops.object.mode_set(mode='EDIT')
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_OT_refine(bpy.types.Operator):
    bl_idname = 'cutcount.refine'; bl_label = '选中环重拓扑到目标点数'; bl_options = {'REGISTER', 'UNDO'}
    def execute(self, context):
        try:
            obj = active_mesh(context); require_work_copy(obj)
            if obj.mode != 'OBJECT': bpy.ops.object.mode_set(mode='OBJECT')
            role = int(context.scene.cutcount_role); name = role_name(context.scene)
            old, new, added = refine_group(obj, name, role, context.scene.cutcount_target)
            context.scene.cutcount_report = "%s：%d → %d，新增 %d；旧点位移=0" % (name, old, new, added)
            return {'FINISHED'}
        except Exception as exc: self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_OT_standard_target(bpy.types.Operator):
    bl_idname = 'cutcount.standard_target'; bl_label = '使用接口标准点数'; bl_options = {'REGISTER', 'UNDO'}
    def execute(self, context):
        role = int(context.scene.cutcount_role)
        context.scene.cutcount_target = standard_target_for_role(role)
        context.scene.cutcount_report = "%s：目标点数设为 %d" % (
            role_name(context.scene), context.scene.cutcount_target)
        return {'FINISHED'}


class CUTCOUNT_OT_cut(bpy.types.Operator):
    bl_idname = 'cutcount.cut'; bl_label = '沿接缝断开并分离'; bl_options = {'REGISTER', 'UNDO'}
    def execute(self, context):
        try:
            obj = active_mesh(context); require_work_copy(obj)
            require_topology_editable(obj)
            if obj.mode != 'OBJECT': bpy.ops.object.mode_set(mode='OBJECT')
            role = int(context.scene.cutcount_role); name = role_name(context.scene)
            order = stored_cycle(obj, name, role)
            seam_edges = cycle_edge_keys(order)
            auto_separate = context.scene.cutcount_auto_separate
            if auto_separate:
                regions = face_region_count_after_cycle_cut(obj.data, order)
                if regions != 2:
                    raise RuntimeError(
                        "该接缝断开后会得到 %d 个面区域而不是 2 个；可能含松散配饰。"
                        "请关闭自动分离，仅断开接缝后手动归属配饰" % regions)
            bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='DESELECT'); bpy.ops.object.mode_set(mode='OBJECT')
            for edge in obj.data.edges:
                edge.select = tuple(sorted(edge.vertices)) in seam_edges
            bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.edge_split()
            if auto_separate:
                bpy.ops.mesh.separate(type='LOOSE')
            bpy.ops.object.mode_set(mode='OBJECT')
            action = "断开并分离为两个对象" if auto_separate else "仅断开（配饰归属请手动处理）"
            context.scene.cutcount_report = "已沿 %s %s；未执行对齐/吸附/平滑" % (name, action)
            return {'FINISHED'}
        except Exception as exc: self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_OT_validate(bpy.types.Operator):
    bl_idname = 'cutcount.validate'; bl_label = '验证当前接缝'; bl_options = {'REGISTER'}
    def execute(self, context):
        try:
            obj = active_mesh(context)
            if obj.mode != 'OBJECT': bpy.ops.object.mode_set(mode='OBJECT')
            role = int(context.scene.cutcount_role); name = role_name(context.scene)
            order = stored_cycle(obj, name, role)
            standard = standard_target_for_role(role)
            suffix = "，符合标准" if len(order) == standard else "，标准应为 %d" % standard
            context.scene.cutcount_report = "%s：PASS，%d 点 / %d 边%s" % (
                name, len(order), len(order), suffix)
            return {'FINISHED'}
        except Exception as exc: self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class CUTCOUNT_OT_export(bpy.types.Operator):
    bl_idname = 'cutcount.export'; bl_label = '写入 UV2 + 导出 JSON'; bl_options = {'REGISTER', 'UNDO'}
    def execute(self, context):
        try:
            obj = active_mesh(context)
            if obj.mode != 'OBJECT': bpy.ops.object.mode_set(mode='OBJECT')
            mesh = obj.data; layer = ensure_modseam_uv2(mesh)
            for datum in layer.data: datum.uv = (0.0, 0.0)
            groups = []
            for role, name in sorted(ROLE_NAMES.items()):
                indices = group_indices(obj, name)
                if not indices: continue
                order = stored_cycle(obj, name, role); order_map = {v: i + 1 for i, v in enumerate(order)}
                for loop in mesh.loops:
                    if loop.vertex_index in order_map:
                        layer.data[loop.index].uv = (float(role), float(order_map[loop.vertex_index]))
                groups.append({'name': name, 'role': role, 'count': len(order),
                               'order_method': 'closed_edge_cycle',
                               'points': [{'id': i + 1, 'vertex_index_blender': v,
                                           'object_local': list(mesh.vertices[v].co)}
                                          for i, v in enumerate(order)]})
            if not groups: raise RuntimeError("当前对象没有受支持的接缝组")
            version = '.'.join(str(item) for item in bl_info['version'])
            data = {'schema': 'SeamGroupManifest', 'schema_version': 2,
                    'producer': 'Seam Cut & Count Only ' + version,
                    'alignment_owner': 'Unity', 'object': obj.name, 'mesh': mesh.name,
                    'uv_channel': 'MODSEAM_ID', 'uv_channel_index': 1, 'groups': groups}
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
        row = layout.row(align=True); row.prop(context.scene, 'cutcount_target'); row.operator('cutcount.standard_target', text='标准')
        layout.operator('cutcount.refine', icon='MOD_SUBSURF')
        layout.prop(context.scene, 'cutcount_auto_separate')
        layout.operator('cutcount.cut', icon='SCULPTMODE_HLT')
        layout.separator(); layout.prop(context.scene, 'cutcount_export_path'); layout.operator('cutcount.export', icon='EXPORT')
        if context.scene.cutcount_report:
            layout.box().label(text=context.scene.cutcount_report)


CLASSES = (CUTCOUNT_OT_work_copy, CUTCOUNT_OT_mark, CUTCOUNT_OT_refine, CUTCOUNT_OT_standard_target,
           CUTCOUNT_OT_cut, CUTCOUNT_OT_validate, CUTCOUNT_OT_export, CUTCOUNT_PT_panel)


def register():
    for cls in CLASSES: bpy.utils.register_class(cls)
    bpy.types.Scene.cutcount_role = bpy.props.EnumProperty(name='接缝角色', items=ROLE_ITEMS, default='5')
    bpy.types.Scene.cutcount_target = bpy.props.IntProperty(name='目标点数', default=64, min=3, max=4096)
    bpy.types.Scene.cutcount_auto_separate = bpy.props.BoolProperty(
        name='切后自动分成两个对象', default=True,
        description='仅适用于断开后恰好形成两个面区域的单一连接网格；松散配饰模型请关闭')
    bpy.types.Scene.cutcount_export_path = bpy.props.StringProperty(name='接缝清单', default='//character.seamgroups.json', subtype='FILE_PATH')
    bpy.types.Scene.cutcount_report = bpy.props.StringProperty(default='')


def unregister():
    for name in ('cutcount_report', 'cutcount_export_path', 'cutcount_auto_separate',
                 'cutcount_target', 'cutcount_role'):
        if hasattr(bpy.types.Scene, name): delattr(bpy.types.Scene, name)
    for cls in reversed(CLASSES): bpy.utils.unregister_class(cls)


if __name__ == '__main__': register()
