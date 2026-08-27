import bpy
import bmesh
import json
import sys
from pathlib import Path
from mathutils import Vector

SOURCE_BLEND = Path(r"C:\Users\Administrator\Desktop\人物\gp用来测试了.blend")
ADDON_DIR = Path(r"C:\Users\Administrator\Desktop\重绘制测试\blender_addons")
TEMPLATE_PATH = Path(r"C:\Users\Administrator\Desktop\人物\gp插件接缝测试_v06\Waist72_v1.json")
WORK_ROOT = Path(r"C:\Users\Administrator\Desktop\人物\gp用来测试了")
OUTPUT = WORK_ROOT / "02_导出"
OUTPUT.mkdir(parents=True, exist_ok=True)

sys.path.insert(0, str(ADDON_DIR))
import modular_seam_tool as mst
import seam_group_exchange as sgx
try:
    sgx.register()
except Exception:
    pass

template = json.loads(TEMPLATE_PATH.read_text(encoding="utf-8"))


def group_members(obj, name, threshold=0.5):
    group = obj.vertex_groups.get(name)
    if not group:
        return set()
    return {
        vertex.index
        for vertex in obj.data.vertices
        if any(item.group == group.index and item.weight > threshold for item in vertex.groups)
    }


def boundary_components(obj):
    mesh = obj.data
    edge_use = {tuple(sorted(edge.vertices)): 0 for edge in mesh.edges}
    for polygon in mesh.polygons:
        values = polygon.vertices
        for i in range(len(values)):
            key = tuple(sorted((values[i], values[(i + 1) % len(values)])))
            edge_use[key] = edge_use.get(key, 0) + 1
    adjacency = {}
    for (a, b), count in edge_use.items():
        if count != 1:
            continue
        adjacency.setdefault(a, set()).add(b)
        adjacency.setdefault(b, set()).add(a)
    remaining = set(adjacency)
    result = []
    while remaining:
        seed = next(iter(remaining))
        stack = [seed]
        component = set()
        while stack:
            value = stack.pop()
            if value in component:
                continue
            component.add(value)
            stack.extend(adjacency.get(value, ()))
        remaining.difference_update(component)
        result.append((component, all(len(adjacency[v]) == 2 for v in component)))
    return result


def ensure_subject_waist_groups(obj):
    upper = group_members(obj, "REGION_UPPER")
    lower = group_members(obj, "REGION_LOWER")
    candidates = []
    for component, simple in boundary_components(obj):
        points = [obj.matrix_world @ obj.data.vertices[index].co for index in component]
        center_z = sum(point.z for point in points) / len(points)
        if simple and len(component) >= 20 and 0.44 < center_z < 0.56:
            candidates.append((component, center_z, len(component & upper), len(component & lower)))
    if len(candidates) != 2:
        raise RuntimeError(f"Subject expected two waist loops, found {[(len(c[0]), c[1]) for c in candidates]}")
    for role, region_index in (("中下_中", 2), ("中下_下", 3)):
        component = max(candidates, key=lambda item: item[region_index])[0]
        group = obj.vertex_groups.get(role) or obj.vertex_groups.new(name=role)
        group.add(list(component), 1.0, "REPLACE")


def duplicate_work(source, name):
    collection = bpy.data.collections.new("MODSEAM_WORK_" + name)
    bpy.context.scene.collection.children.link(collection)
    work = source.copy()
    work.data = source.data.copy()
    work.name = name
    collection.objects.link(work)
    return work, collection


def target_world_points(obj):
    return mst.points_from_reference(
        obj, template["positions"], template["coordinate_space"], template["reference_bone"]
    )


def apply_waist72(work):
    points = target_world_points(work)
    middle = mst.append_strip_to_targets(work, "中下_中", points)
    lower = mst.append_strip_to_targets(work, "中下_下", points)
    return middle, lower


def encode_uv2(work):
    mesh = work.data
    layer = mesh.uv_layers.get("MODSEAM_ID") or mesh.uv_layers.new(name="MODSEAM_ID")
    for value in layer.data:
        value.uv = (0.0, 0.0)
    role_attr = mesh.attributes["modseam_role"]
    order_attr = mesh.attributes["modseam_order"]
    counts = {3: set(), 4: set()}
    for loop in mesh.loops:
        role = role_attr.data[loop.vertex_index].value
        if role in counts:
            order = order_attr.data[loop.vertex_index].value + 1
            layer.data[loop.index].uv = (float(role), float(order))
            counts[role].add(order)
    if counts[3] != set(range(1, 73)) or counts[4] != set(range(1, 73)):
        raise RuntimeError(f"UV2 encoding incomplete: {len(counts[3])}/{len(counts[4])}")


def keep_region(obj, region):
    group = obj.vertex_groups.get(region)
    if not group:
        raise RuntimeError(f"Missing {region}")
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    deform = bm.verts.layers.deform.active
    remove = [v for v in bm.verts if deform is None or group.index not in v[deform]]
    bmesh.ops.delete(bm, geom=remove, context="VERTS")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()


def split_parts(work, collection, label):
    result = []
    for suffix, region in (("上", "REGION_HEAD"), ("中", "REGION_UPPER"), ("下", "REGION_LOWER")):
        part = work.copy()
        part.data = work.data.copy()
        part.name = label + suffix
        collection.objects.link(part)
        keep_region(part, region)
        result.append(part)
    collection.objects.unlink(work)
    bpy.data.objects.remove(work, do_unlink=True)
    return result


def export_parts(parts, armature, path):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in parts + [armature]:
        obj.hide_set(False)
        obj.hide_viewport = False
        obj.select_set(True)
    bpy.context.view_layer.objects.active = armature
    bpy.ops.export_scene.fbx(
        filepath=str(path), use_selection=True, object_types={"MESH", "ARMATURE"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", use_space_transform=True,
        bake_space_transform=False, add_leaf_bones=False, use_armature_deform_only=True,
        use_mesh_modifiers=True, bake_anim=False, path_mode="AUTO", axis_forward="-Z", axis_up="Y"
    )


report = {"source": str(SOURCE_BLEND), "source_modified": False, "template": template["template_id"], "characters": {}}
for source_name, label in (("人_完整合并", "人"), ("久经沙场_完整合并", "久经沙场")):
    source = bpy.data.objects[source_name]
    before = (len(source.data.vertices), len(source.data.polygons))
    work, collection = duplicate_work(source, label + "_Waist72工作副本")
    if label == "人":
        ensure_subject_waist_groups(work)
    source_counts = {role: len(group_members(work, role)) for role in ("中下_中", "中下_下")}
    middle, lower = apply_waist72(work)
    encode_uv2(work)
    parts = split_parts(work, collection, label)
    part_data = []
    manifests = []
    for part in parts:
        uv2 = part.data.uv_layers.get("MODSEAM_ID")
        payload = {3: set(), 4: set()}
        if uv2:
            for loop in part.data.loops:
                role = round(uv2.data[loop.index].uv.x)
                order = round(uv2.data[loop.index].uv.y)
                if role in payload and order > 0:
                    payload[role].add(order)
        part_data.append({"name": part.name, "vertices": len(part.data.vertices), "role3": len(payload[3]), "role4": len(payload[4])})
        if len(payload[3]) or len(payload[4]):
            manifest_path = OUTPUT / f"{part.name}.seamgroups"
            bpy.context.scene.seamx_object = part
            bpy.context.scene.seamx_reference_bone = "mixamorig:Hips"
            bpy.context.scene.seamx_export_path = str(manifest_path)
            result = bpy.ops.seamx.export()
            if 'FINISHED' not in result:
                raise RuntimeError(f"Manifest export failed for {part.name}")
            manifests.append(str(manifest_path))
    armature = mst.deform_armature(parts[0])
    fbx_path = OUTPUT / f"{label}_命名组Waist72三段.fbx"
    export_parts(parts, armature, fbx_path)
    report["characters"][label] = {
        "source_counts": source_counts, "target_middle": middle, "target_lower": lower,
        "parts": part_data, "fbx": str(fbx_path),
        "manifests": manifests,
        "source_unchanged": before == (len(source.data.vertices), len(source.data.polygons)),
    }

blend_path = WORK_ROOT / "01_备份与副本" / "gp用来测试了_命名组Waist72工作副本.blend"
bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
report["work_blend"] = str(blend_path)
(WORK_ROOT / "03_报告" / "命名组Waist72导出报告.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
print(json.dumps(report, ensure_ascii=False, indent=2))
