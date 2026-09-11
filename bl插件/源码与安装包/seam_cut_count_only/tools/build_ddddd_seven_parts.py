import bpy
import bmesh
import heapq
import importlib.util
import json
import sys
from collections import Counter
from pathlib import Path


ROOT = Path("C:/Users/Administrator")
PLUGIN = ROOT / "Documents/New project/work_clothes_unity_character_upload" / "\u0062\u006c\u63d2\u4ef6" / "\u6e90\u7801\u4e0e\u5b89\u88c5\u5305" / "seam_cut_count_only/__init__.py"
UNITY_OUT = ROOT / "My projec/Assets/DDDDD/SourceModels"
WORK_OUT = ROOT / "Desktop/\u5468\u4e8c\u6a21\u578b\u5904\u7406/\u5468\u4e09\u7537\u65b0\u5904\u7406/GPT\u5904\u7406\u7ed3\u679c"
OUTPUT_BLEND = WORK_OUT / "DDDDD_\u4e03\u90e8\u4ef6\u4e94\u69fd\u4f4d_\u7d22\u5f15\u8fc1\u79fb_v03.blend"
REPORT = WORK_OUT / "DDDDD_\u4e03\u90e8\u4ef6\u4e94\u69fd\u4f4d_\u7d22\u5f15\u8fc1\u79fb_v03.json"

spec = importlib.util.spec_from_file_location("seam_cut_count_only_ddddd_v3", str(PLUGIN))
addon = importlib.util.module_from_spec(spec)
spec.loader.exec_module(addon)

HEAD_TOP = "\u5934\u4e0a\u8863"
TOP_PANTS = "\u4e0a\u8863\u4e0b\u8863"
TOP_LEFT_ARM = "\u4e0a\u8863\u5de6\u81c2"
TOP_RIGHT_ARM = "\u4e0a\u8863\u53f3\u81c2"
PANTS_LEFT_FOOT = "\u4e0b\u8863\u5de6\u811a"
PANTS_RIGHT_FOOT = "\u4e0b\u8863\u53f3\u811a"

CHARACTERS = (
    {
        "label": "\u521d\u59cb",
        "unbound": "\u521d\u59cb",
        "bound": "\u521d\u59cb.002",
    },
    {
        "label": "\u4e45\u7ecf\u6c99\u573a",
        "unbound": "\u4e45\u7ecf\u6c99\u573a",
        "bound": "\u4e45\u7ecf\u6c99\u573a.001",
    },
)

TRANSFER_SPECS = (
    (HEAD_TOP, "DDDDD_NECK", 1, 24),
    (TOP_PANTS, "DDDDD_WAIST", 3, 72),
    (TOP_LEFT_ARM, "DDDDD_WRIST_L", 5, 64),
    (TOP_RIGHT_ARM, "DDDDD_WRIST_R", 7, 64),
    (PANTS_LEFT_FOOT, "DDDDD_ANKLE_L", 9, 64),
    (PANTS_RIGHT_FOOT, "DDDDD_ANKLE_R", 11, 64),
)


def load_external_config():
    """Optional Blender CLI configuration after ``-- <config.json>``.

    With no configuration the historical male DDDDD paths and object names above
    remain unchanged.  A configured run can point at another same-topology pair
    and map arbitrary/manual vertex-group names onto the six semantic seams.
    """
    if "--" not in sys.argv:
        return {}
    arguments = sys.argv[sys.argv.index("--") + 1:]
    if not arguments:
        return {}
    path = Path(arguments[0])
    if not path.is_file():
        raise RuntimeError(f"DDDDD config does not exist: {path}")
    with path.open("r", encoding="utf-8") as stream:
        return json.load(stream)


EXTERNAL_CONFIG = load_external_config()
if EXTERNAL_CONFIG:
    UNITY_OUT = Path(EXTERNAL_CONFIG["fbx_output"])
    WORK_OUT = Path(EXTERNAL_CONFIG["work_output"])
    OUTPUT_BLEND = Path(EXTERNAL_CONFIG["output_blend"])
    REPORT = Path(EXTERNAL_CONFIG["report"])
    CHARACTERS = tuple(EXTERNAL_CONFIG["characters"])
    source_groups = EXTERNAL_CONFIG.get("source_groups", {})
    target_counts = EXTERNAL_CONFIG.get("target_counts", {})
    TRANSFER_SPECS = (
        (source_groups.get("head_top", HEAD_TOP), "DDDDD_NECK", 1,
         int(target_counts.get("head_top", 24))),
        (source_groups.get("top_pants", TOP_PANTS), "DDDDD_WAIST", 3,
         int(target_counts.get("top_pants", 72))),
        (source_groups.get("top_left_arm", TOP_LEFT_ARM), "DDDDD_WRIST_L", 5,
         int(target_counts.get("top_left_arm", target_counts.get("wrist", 64)))),
        (source_groups.get("top_right_arm", TOP_RIGHT_ARM), "DDDDD_WRIST_R", 7,
         int(target_counts.get("top_right_arm", target_counts.get("wrist", 64)))),
        (source_groups.get("pants_left_foot", PANTS_LEFT_FOOT), "DDDDD_ANKLE_L", 9,
         int(target_counts.get("pants_left_foot", target_counts.get("ankle", 64)))),
        (source_groups.get("pants_right_foot", PANTS_RIGHT_FOOT), "DDDDD_ANKLE_R", 11,
         int(target_counts.get("pants_right_foot", target_counts.get("ankle", 64)))),
    )

TARGET_COUNT_BY_GROUP = {work_group: target_count
                         for _, work_group, _, target_count in TRANSFER_SPECS}


def group_members(obj, name, threshold=0.5):
    group = obj.vertex_groups.get(name)
    if group is None:
        return []
    result = []
    for vertex in obj.data.vertices:
        if any(item.group == group.index and item.weight > threshold for item in vertex.groups):
            result.append(vertex.index)
    return result


def selected_vertices(obj):
    return [vertex.index for vertex in obj.data.vertices if vertex.select]


def validate_same_topology(source, bound):
    counts_source = (len(source.data.vertices), len(source.data.edges), len(source.data.polygons))
    counts_bound = (len(bound.data.vertices), len(bound.data.edges), len(bound.data.polygons))
    if counts_source != counts_bound:
        raise RuntimeError(f"{source.name}/{bound.name}: topology counts differ {counts_source} != {counts_bound}")
    for index in range(len(source.data.polygons)):
        if tuple(source.data.polygons[index].vertices) != tuple(bound.data.polygons[index].vertices):
            raise RuntimeError(f"{source.name}/{bound.name}: polygon vertex indices differ at polygon {index}")
    source_edges = {tuple(sorted(edge.vertices)) for edge in source.data.edges}
    bound_edges = {tuple(sorted(edge.vertices)) for edge in bound.data.edges}
    if source_edges != bound_edges:
        raise RuntimeError(f"{source.name}/{bound.name}: edge vertex index sets differ")
    return {
        "source_counts": counts_source,
        "bound_counts": counts_bound,
        "same_polygon_vertex_indices": True,
        "same_edge_vertex_sets": True,
    }


def induced_components(obj, indices):
    indices = set(indices)
    adjacency = {index: set() for index in indices}
    for edge in obj.data.edges:
        a, b = map(int, edge.vertices)
        if a in indices and b in indices:
            adjacency[a].add(b)
            adjacency[b].add(a)
    unseen = set(indices)
    components = []
    while unseen:
        seed = unseen.pop()
        component = {seed}
        stack = [seed]
        while stack:
            current = stack.pop()
            found = adjacency[current] & unseen
            unseen.difference_update(found)
            component.update(found)
            stack.extend(found)
        components.append((component, adjacency))
    return components


def closed_component(obj, indices):
    candidates = []
    for component, adjacency in induced_components(obj, indices):
        if len(component) >= 3 and all(len(adjacency[index]) == 2 for index in component):
            candidates.append(component)
    return max(candidates, key=len) if candidates else None


def repair_open_cycle(obj, indices):
    components = induced_components(obj, indices)
    if not components:
        raise RuntimeError(f"{obj.name}: empty seam group")
    component, internal = max(components, key=lambda item: len(item[0]))
    degree = {index: len(internal[index]) for index in component}
    endpoints = [index for index, value in degree.items() if value == 1]
    if len(endpoints) != 2 or any(value not in (1, 2) for value in degree.values()):
        raise RuntimeError(f"{obj.name}: seam is not a simple open path; degree={dict(Counter(degree.values()))}")

    center = sum((obj.matrix_world @ obj.data.vertices[index].co for index in component),
                 obj.matrix_world.translation.copy())
    center -= obj.matrix_world.translation
    center /= len(component)
    graph = {vertex.index: [] for vertex in obj.data.vertices}
    for edge in obj.data.edges:
        a, b = map(int, edge.vertices)
        pa = obj.matrix_world @ obj.data.vertices[a].co
        pb = obj.matrix_world @ obj.data.vertices[b].co
        length = (pa - pb).length
        graph[a].append((b, length))
        graph[b].append((a, length))

    start, goal = endpoints
    queue = [(0.0, 0, start)]
    costs = {start: 0.0}
    previous = {start: None}
    while queue:
        cost, steps, current = heapq.heappop(queue)
        if current == goal:
            break
        if steps >= 48:
            continue
        for neighbour, edge_length in graph[current]:
            if neighbour in component and neighbour not in (start, goal):
                continue
            point = obj.matrix_world @ obj.data.vertices[neighbour].co
            plane_penalty = abs(point.z - center.z)
            radial_penalty = abs((point - center).length - (obj.matrix_world @ obj.data.vertices[current].co - center).length)
            next_cost = cost + edge_length + plane_penalty * 5.0 + radial_penalty * 0.25
            if next_cost >= costs.get(neighbour, 1e30):
                continue
            costs[neighbour] = next_cost
            previous[neighbour] = current
            heapq.heappush(queue, (next_cost, steps + 1, neighbour))
    if goal not in previous:
        raise RuntimeError(f"{obj.name}: cannot close seam path between {start} and {goal}")
    path = []
    current = goal
    while current is not None:
        path.append(current)
        current = previous[current]
    repaired = component | set(path)
    cycle = closed_component(obj, repaired)
    if cycle is None:
        raise RuntimeError(f"{obj.name}: repaired seam is not a closed cycle; path={path}")
    return cycle, path


def source_indices(source, group_name):
    indices = group_members(source, group_name)
    promoted_selection = False
    if not indices and group_name == HEAD_TOP:
        indices = selected_vertices(source)
        promoted_selection = bool(indices)
    if not indices:
        raise RuntimeError(f"{source.name}: source group {group_name} is empty")
    policy = EXTERNAL_CONFIG.get("source_group_component_policy", {}).get(group_name)
    if policy:
        components = []
        for component, adjacency in induced_components(source, indices):
            if len(component) >= 3 and all(len(adjacency[index]) == 2 for index in component):
                points = [source.matrix_world @ source.data.vertices[index].co for index in component]
                center = sum(points[1:], points[0].copy()) / len(points)
                components.append((component, center))
        if not components:
            raise RuntimeError(f"{source.name}: source group {group_name} has no closed component")
        if policy == "highest_world_z":
            indices = list(max(components, key=lambda item: item[1].z)[0])
        elif policy == "lowest_world_z":
            indices = list(min(components, key=lambda item: item[1].z)[0])
        elif policy == "largest":
            indices = list(max(components, key=lambda item: len(item[0]))[0])
        elif policy == "single":
            if len(components) != 1:
                raise RuntimeError(
                    f"{source.name}: source group {group_name} has {len(components)} closed components")
            indices = list(components[0][0])
        else:
            raise RuntimeError(f"Unknown component policy {policy!r} for {group_name}")
    return indices, promoted_selection


def transfer_and_refine(source, work, source_group, work_group, role, target_count):
    indices, promoted = source_indices(source, source_group)
    if max(indices) >= len(work.data.vertices):
        raise RuntimeError(f"{source.name}/{work.name}: source group index exceeds bound mesh")
    group = work.vertex_groups.get(work_group) or work.vertex_groups.new(name=work_group)
    group.remove(range(len(work.data.vertices)))
    group.add(indices, 1.0, "REPLACE")
    cycle = closed_component(work, indices)
    repair_path = []
    if cycle is None:
        cycle, repair_path = repair_open_cycle(work, indices)
    order = addon.ordered_cycle(work, cycle)
    addon.set_group_and_ids(work, work_group, order, role)
    old_count, new_count, inserted = addon.refine_group(work, work_group, role, target_count)
    final_order = addon.stored_cycle(work, work_group, role)
    if len(final_order) != target_count:
        raise RuntimeError(f"{work.name}/{work_group}: final count {len(final_order)} != {target_count}")
    return {
        "source_group": source_group,
        "target_group": work_group,
        "source_assigned_count": len(indices),
        "promoted_saved_selection": promoted,
        "repair_path_vertices": len(repair_path),
        "old_cycle_count": old_count,
        "new_cycle_count": new_count,
        "inserted": inserted,
    }


def armature_for(obj):
    for modifier in obj.modifiers:
        if modifier.type == "ARMATURE" and modifier.object:
            return modifier.object
    if obj.parent and obj.parent.type == "ARMATURE":
        return obj.parent
    raise RuntimeError(f"{obj.name}: no armature")


def seam_center(obj, name, role):
    order = addon.stored_cycle(obj, name, role)
    center = obj.matrix_world.translation.copy()
    center.zero()
    for index in order:
        center += obj.matrix_world @ obj.data.vertices[index].co
    return center / len(order)


def split_by_seams(obj):
    seam_edges = set()
    for _, name, role, _ in TRANSFER_SPECS:
        seam_edges.update(addon.cycle_edge_keys(addon.stored_cycle(obj, name, role)))

    edge_faces = {}
    for polygon in obj.data.polygons:
        for edge_key in polygon.edge_keys:
            edge_faces.setdefault(tuple(sorted(edge_key)), []).append(polygon.index)
    adjacency = {polygon.index: set() for polygon in obj.data.polygons}
    for edge_key, faces in edge_faces.items():
        if edge_key in seam_edges:
            continue
        for face_index in faces:
            adjacency[face_index].update(other for other in faces if other != face_index)

    regions = []
    unseen = set(adjacency)
    while unseen:
        seed = unseen.pop()
        region = {seed}
        stack = [seed]
        while stack:
            current = stack.pop()
            found = adjacency[current] & unseen
            unseen.difference_update(found)
            region.update(found)
            stack.extend(found)
        regions.append(region)

    # Extract every face region from an untouched copy of the same skinned mesh.
    # The two sides retain identical seam positions and interpolated weights/UVs;
    # no vertex is moved and no nearest-point projection is involved.
    parts = []
    collection = obj.users_collection[0]
    for region_index, region in enumerate(regions):
        part = obj.copy()
        part.data = obj.data.copy()
        part.name = f"{obj.name}_REGION_{region_index:03d}"
        part["DDDDD_SPLIT_TOKEN"] = obj.name
        collection.objects.link(part)
        bm = bmesh.new()
        bm.from_mesh(part.data)
        bm.faces.ensure_lookup_table()
        remove_faces = [face for face in bm.faces if face.index not in region]
        if remove_faces:
            bmesh.ops.delete(bm, geom=remove_faces, context="FACES")
        remove_vertices = [vertex for vertex in bm.verts if not vertex.link_faces]
        if remove_vertices:
            bmesh.ops.delete(bm, geom=remove_vertices, context="VERTS")
        bm.to_mesh(part.data)
        bm.free()
        part.data.update()
        parts.append(part)

    bpy.data.objects.remove(obj, do_unlink=True)
    return parts


def object_center_world(obj):
    if not obj.data.vertices:
        return obj.matrix_world.translation.copy()
    total = obj.matrix_world.translation.copy()
    total.zero()
    for vertex in obj.data.vertices:
        total += obj.matrix_world @ vertex.co
    return total / len(obj.data.vertices)


def seam_signature(obj):
    return frozenset(name for _, name, _, _ in TRANSFER_SPECS if group_members(obj, name))


def classify_parts(parts, centers):
    neck = "DDDDD_NECK"
    waist = "DDDDD_WAIST"
    wrist_l = "DDDDD_WRIST_L"
    wrist_r = "DDDDD_WRIST_R"
    ankle_l = "DDDDD_ANKLE_L"
    ankle_r = "DDDDD_ANKLE_R"
    slots = {slot: [] for slot in ("H", "T", "P", "GL", "GR", "SL", "SR")}
    unresolved = []
    character_center_x = (centers[wrist_l].x + centers[wrist_r].x) * 0.5
    for part in parts:
        signature = seam_signature(part)
        point = object_center_world(part)
        # AI meshes often contain disconnected sleeves/collars. The two sides
        # of one seam can therefore be separate face regions with the same
        # one-role signature. Decide the side from that seam's own center.
        if neck in signature:
            slot = "H" if point.z > centers[neck].z else "T"
        elif waist in signature:
            slot = "P" if point.z < centers[waist].z else "T"
        elif wrist_l in signature:
            slot = "GL" if abs(point.x - character_center_x) > abs(centers[wrist_l].x - character_center_x) else "T"
        elif wrist_r in signature:
            slot = "GR" if abs(point.x - character_center_x) > abs(centers[wrist_r].x - character_center_x) else "T"
        elif ankle_l in signature:
            slot = "SL" if point.z < centers[ankle_l].z else "P"
        elif ankle_r in signature:
            slot = "SR" if point.z < centers[ankle_r].z else "P"
        else:
            unresolved.append(part)
            continue
        slots[slot].append(part)

    # Disconnected hair, belts, pouches, cuffs and shoe details do not carry the
    # seam group. Classify them from the six real seam centers, never a fixed
    # template position.
    neck_z = centers[neck].z
    waist_z = centers[waist].z
    ankle_z = (centers[ankle_l].z + centers[ankle_r].z) * 0.5
    wrist_radius = min(abs(centers[wrist_l].x - character_center_x),
                       abs(centers[wrist_r].x - character_center_x)) * 0.82
    for part in unresolved:
        point = object_center_world(part)
        if point.z > neck_z:
            slot = "H"
        elif point.z < ankle_z:
            slot = "SL" if (point - centers[ankle_l]).length <= (point - centers[ankle_r]).length else "SR"
        elif abs(point.x - character_center_x) > wrist_radius and point.z > waist_z:
            slot = "GL" if (point - centers[wrist_l]).length <= (point - centers[wrist_r]).length else "GR"
        elif point.z < waist_z:
            slot = "P"
        else:
            slot = "T"
        slots[slot].append(part)
    return slots


def join_slot(objects, name):
    if not objects:
        raise RuntimeError(f"{name}: slot is empty")
    bpy.ops.object.select_all(action="DESELECT")
    active = max(objects, key=lambda item: len(item.data.polygons))
    for item in objects:
        item.hide_set(False)
        item.select_set(True)
    bpy.context.view_layer.objects.active = active
    if len(objects) > 1:
        bpy.ops.object.join()
    active.name = name
    if "DDDDD_SPLIT_TOKEN" in active:
        del active["DDDDD_SPLIT_TOKEN"]
    return active


def rename_role(obj, old_name, old_role, new_name, new_role):
    order = addon.stored_cycle(obj, old_name, old_role)
    addon.set_group_and_ids(obj, new_name, order, new_role)
    old_group = obj.vertex_groups.get(old_name)
    if old_group and old_name != new_name:
        obj.vertex_groups.remove(old_group)


def boundary_cycles(obj):
    edge_faces = {}
    for polygon in obj.data.polygons:
        for edge_key in polygon.edge_keys:
            edge_faces.setdefault(tuple(sorted(edge_key)), []).append(polygon.index)
    boundary_edges = [edge_key for edge_key, faces in edge_faces.items() if len(faces) == 1]
    adjacency = {}
    for a, b in boundary_edges:
        adjacency.setdefault(a, set()).add(b)
        adjacency.setdefault(b, set()).add(a)
    unseen = set(adjacency)
    cycles = []
    while unseen:
        seed = unseen.pop()
        component = {seed}
        stack = [seed]
        while stack:
            current = stack.pop()
            found = adjacency[current] & unseen
            unseen.difference_update(found)
            component.update(found)
            stack.extend(found)
        if len(component) >= 3 and all(len(adjacency[index]) == 2 for index in component):
            cycles.append(component)
    return cycles


def order_boundary_cycle(obj, cycle):
    cycle = set(cycle)
    edge_faces = {}
    for polygon in obj.data.polygons:
        for edge_key in polygon.edge_keys:
            edge_faces.setdefault(tuple(sorted(edge_key)), []).append(polygon.index)
    adjacency = {index: [] for index in cycle}
    for (a, b), faces in edge_faces.items():
        if len(faces) == 1 and a in cycle and b in cycle:
            adjacency[a].append(b)
            adjacency[b].append(a)
    if any(len(neighbours) != 2 for neighbours in adjacency.values()):
        raise RuntimeError(f"{obj.name}: selected boundary is not one closed boundary cycle")
    start = min(cycle)
    order = [start]
    previous = None
    current = start
    while True:
        choices = sorted(index for index in adjacency[current] if index != previous)
        next_index = choices[0]
        if next_index == start:
            break
        if next_index in order:
            raise RuntimeError(f"{obj.name}: boundary cycle repeats vertex {next_index}")
        order.append(next_index)
        previous, current = current, current
        current = next_index
    if len(order) != len(cycle):
        raise RuntimeError(f"{obj.name}: boundary ordering reached {len(order)} of {len(cycle)} vertices")
    return order


def ensure_part_cycle(obj, group_name, role, expected, reference_center):
    current = group_members(obj, group_name)
    try:
        order = addon.stored_cycle(obj, group_name, role)
        if len(order) == expected:
            return {"recovered": False, "count": expected}
    except RuntimeError:
        order = None

    current_set = set(current)
    candidates = []
    for cycle in boundary_cycles(obj):
        if len(cycle) > expected:
            continue
        center = obj.matrix_world.translation.copy()
        center.zero()
        for index in cycle:
            center += obj.matrix_world @ obj.data.vertices[index].co
        center /= len(cycle)
        overlap = len(cycle & current_set)
        distance = (center - reference_center).length
        candidates.append((-overlap, distance, abs(expected - len(cycle)), cycle, center))
    if not candidates:
        raise RuntimeError(f"{obj.name}/{group_name}: no boundary cycle can be refined to {expected}")
    print("DDDDD_BOUNDARY_CANDIDATES=" + json.dumps([
        {
            "overlap": -item[0],
            "distance": item[1],
            "count": len(item[3]),
            "center": list(item[4]),
        }
        for item in sorted(candidates, key=lambda value: value[:3])[:12]
    ], ensure_ascii=True))
    _, distance, _, cycle, center = min(candidates, key=lambda item: item[:3])
    recovered_from = len(cycle)
    order = order_boundary_cycle(obj, cycle)
    addon.set_group_and_ids(obj, group_name, order, role)
    old_count, new_count, inserted = addon.refine_group(obj, group_name, role, expected)
    print("DDDDD_BOUNDARY_RECOVERY=" + json.dumps({
        "object": obj.name,
        "group": group_name,
        "previous_group_count": len(current),
        "boundary_count": recovered_from,
        "distance_to_reference": distance,
        "inserted": inserted,
        "final": new_count,
    }, ensure_ascii=True))
    return {
        "recovered": True,
        "previous_group_count": len(current),
        "boundary_count": old_count,
        "distance_to_reference": distance,
        "inserted": inserted,
        "count": new_count,
    }


def bake_uv2(obj, specifications):
    mesh = obj.data
    layer = mesh.uv_layers.get("MODSEAM_ID")
    if layer is None:
        layer = mesh.uv_layers.new(name="MODSEAM_ID")
    for item in layer.data:
        item.uv = (0.0, 0.0)
    per_vertex = {}
    result = []
    for role, group_name, expected in specifications:
        order = addon.stored_cycle(obj, group_name, role)
        if len(order) != expected:
            raise RuntimeError(f"{obj.name}/{group_name}: {len(order)} != {expected}")
        for sequence, vertex_index in enumerate(order, start=1):
            per_vertex[vertex_index] = (float(role), float(sequence))
        result.append({"role": role, "group": group_name, "count": expected})
    for polygon in mesh.polygons:
        for loop_index in polygon.loop_indices:
            value = per_vertex.get(mesh.loops[loop_index].vertex_index)
            if value is not None:
                layer.data[loop_index].uv = value
    return result


def export_fbx(obj, filename):
    armature = armature_for(obj)
    bpy.ops.object.select_all(action="DESELECT")
    obj.hide_set(False)
    armature.hide_set(False)
    obj.select_set(True)
    armature.select_set(True)
    bpy.context.view_layer.objects.active = obj
    path = UNITY_OUT / filename
    bpy.ops.export_scene.fbx(
        filepath=str(path),
        use_selection=True,
        object_types={"MESH", "ARMATURE"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        use_space_transform=True,
        bake_space_transform=False,
        add_leaf_bones=False,
        use_armature_deform_only=True,
        use_mesh_modifiers=True,
        bake_anim=False,
        path_mode="AUTO",
        axis_forward="-Z",
        axis_up="Y",
    )
    return {
        "file": filename,
        "bytes": path.stat().st_size,
        "vertices": len(obj.data.vertices),
        "polygons": len(obj.data.polygons),
        "armature": armature.name,
    }


UNITY_OUT.mkdir(parents=True, exist_ok=True)
WORK_OUT.mkdir(parents=True, exist_ok=True)
report = {
    "source_blend": bpy.data.filepath,
    "method": "same-topology vertex-index transfer from complete unbound mesh to complete skinned mesh",
    "output_blend": str(OUTPUT_BLEND),
    "unity_output": str(UNITY_OUT),
    "characters": [],
}

for character in CHARACTERS:
    label = character["label"]
    source = bpy.data.objects[character["unbound"]]
    bound = bpy.data.objects[character["bound"]]
    topology = validate_same_topology(source, bound)

    work = bound.copy()
    work.data = bound.data.copy()
    work.name = f"DDDDD_WORK_{label}_\u5b8c\u6574\u7ed1\u9aa8_\u4e03\u4ef6"
    bound.users_collection[0].objects.link(work)
    work.hide_set(False)
    if EXTERNAL_CONFIG.get("copy_materials_from_source", False):
        work.data.materials.clear()
        for material in source.data.materials:
            work.data.materials.append(material)
        for polygon_index, polygon in enumerate(work.data.polygons):
            polygon.material_index = source.data.polygons[polygon_index].material_index

    transfers = []
    for source_group, work_group, role, target_count in TRANSFER_SPECS:
        transfers.append(transfer_and_refine(
            source, work, source_group, work_group, role, target_count))

    centers = {name: seam_center(work, name, role)
               for _, name, role, _ in TRANSFER_SPECS}
    loose_parts = split_by_seams(work)
    print("DDDDD_REGION_DIAGNOSTIC=" + json.dumps([
        {
            "name": part.name,
            "vertices": len(part.data.vertices),
            "polygons": len(part.data.polygons),
            "signature": sorted(seam_signature(part)),
            "group_counts": {name: len(group_members(part, name))
                             for _, name, _, _ in TRANSFER_SPECS
                             if group_members(part, name)},
            "center": list(object_center_world(part)),
        }
        for part in loose_parts if seam_signature(part)
    ], ensure_ascii=True))
    slots = classify_parts(loose_parts, centers)
    slot_counts_before_join = {slot: len(objects) for slot, objects in slots.items()}

    objects = {
        "H": join_slot(slots["H"], f"{label}_H_\u5934\u90e8"),
        "T": join_slot(slots["T"], f"{label}_T_\u4e0a\u8863"),
        "P": join_slot(slots["P"], f"{label}_P_\u88e4\u5b50"),
        "GL": join_slot(slots["GL"], f"{label}_GL_\u5de6\u624b\u5957"),
        "GR": join_slot(slots["GR"], f"{label}_GR_\u53f3\u624b\u5957"),
        "SL": join_slot(slots["SL"], f"{label}_SL_\u5de6\u978b"),
        "SR": join_slot(slots["SR"], f"{label}_SR_\u53f3\u978b"),
    }

    recovery_checks = {
        "H_neck": ensure_part_cycle(objects["H"], "DDDDD_NECK", 1, TARGET_COUNT_BY_GROUP["DDDDD_NECK"], centers["DDDDD_NECK"]),
        "T_neck": ensure_part_cycle(objects["T"], "DDDDD_NECK", 1, TARGET_COUNT_BY_GROUP["DDDDD_NECK"], centers["DDDDD_NECK"]),
        "T_waist": ensure_part_cycle(objects["T"], "DDDDD_WAIST", 3, TARGET_COUNT_BY_GROUP["DDDDD_WAIST"], centers["DDDDD_WAIST"]),
        "P_waist": ensure_part_cycle(objects["P"], "DDDDD_WAIST", 3, TARGET_COUNT_BY_GROUP["DDDDD_WAIST"], centers["DDDDD_WAIST"]),
        "T_wrist_l": ensure_part_cycle(objects["T"], "DDDDD_WRIST_L", 5, TARGET_COUNT_BY_GROUP["DDDDD_WRIST_L"], centers["DDDDD_WRIST_L"]),
        "GL_wrist_l": ensure_part_cycle(objects["GL"], "DDDDD_WRIST_L", 5, TARGET_COUNT_BY_GROUP["DDDDD_WRIST_L"], centers["DDDDD_WRIST_L"]),
        "T_wrist_r": ensure_part_cycle(objects["T"], "DDDDD_WRIST_R", 7, TARGET_COUNT_BY_GROUP["DDDDD_WRIST_R"], centers["DDDDD_WRIST_R"]),
        "GR_wrist_r": ensure_part_cycle(objects["GR"], "DDDDD_WRIST_R", 7, TARGET_COUNT_BY_GROUP["DDDDD_WRIST_R"], centers["DDDDD_WRIST_R"]),
        "P_ankle_l": ensure_part_cycle(objects["P"], "DDDDD_ANKLE_L", 9, TARGET_COUNT_BY_GROUP["DDDDD_ANKLE_L"], centers["DDDDD_ANKLE_L"]),
        "SL_ankle_l": ensure_part_cycle(objects["SL"], "DDDDD_ANKLE_L", 9, TARGET_COUNT_BY_GROUP["DDDDD_ANKLE_L"], centers["DDDDD_ANKLE_L"]),
        "P_ankle_r": ensure_part_cycle(objects["P"], "DDDDD_ANKLE_R", 11, TARGET_COUNT_BY_GROUP["DDDDD_ANKLE_R"], centers["DDDDD_ANKLE_R"]),
        "SR_ankle_r": ensure_part_cycle(objects["SR"], "DDDDD_ANKLE_R", 11, TARGET_COUNT_BY_GROUP["DDDDD_ANKLE_R"], centers["DDDDD_ANKLE_R"]),
    }

    rename_role(objects["H"], "DDDDD_NECK", 1, "\u4e0a\u4e2d_\u4e0a", 1)
    rename_role(objects["T"], "DDDDD_NECK", 1, "\u4e0a\u4e2d_\u4e2d", 2)
    rename_role(objects["T"], "DDDDD_WAIST", 3, "\u4e2d\u4e0b_\u4e2d", 3)
    rename_role(objects["P"], "DDDDD_WAIST", 3, "\u4e2d\u4e0b_\u4e0b", 4)
    rename_role(objects["T"], "DDDDD_WRIST_L", 5, "\u624b\u5de6_\u4e0a\u8863", 5)
    rename_role(objects["GL"], "DDDDD_WRIST_L", 5, "\u624b\u5de6_\u624b", 6)
    rename_role(objects["T"], "DDDDD_WRIST_R", 7, "\u624b\u53f3_\u4e0a\u8863", 7)
    rename_role(objects["GR"], "DDDDD_WRIST_R", 7, "\u624b\u53f3_\u624b", 8)
    rename_role(objects["P"], "DDDDD_ANKLE_L", 9, "\u811a\u8e1d\u5de6_\u88e4\u5b50", 9)
    rename_role(objects["SL"], "DDDDD_ANKLE_L", 9, "\u811a\u8e1d\u5de6_\u978b\u5b50", 10)
    rename_role(objects["P"], "DDDDD_ANKLE_R", 11, "\u811a\u8e1d\u53f3_\u88e4\u5b50", 11)
    rename_role(objects["SR"], "DDDDD_ANKLE_R", 11, "\u811a\u8e1d\u53f3_\u978b\u5b50", 12)

    role_specs = {
        "H": ((1, "\u4e0a\u4e2d_\u4e0a", TARGET_COUNT_BY_GROUP["DDDDD_NECK"]),),
        "T": ((2, "\u4e0a\u4e2d_\u4e2d", TARGET_COUNT_BY_GROUP["DDDDD_NECK"]),
              (3, "\u4e2d\u4e0b_\u4e2d", TARGET_COUNT_BY_GROUP["DDDDD_WAIST"]),
              (5, "\u624b\u5de6_\u4e0a\u8863", TARGET_COUNT_BY_GROUP["DDDDD_WRIST_L"]),
              (7, "\u624b\u53f3_\u4e0a\u8863", TARGET_COUNT_BY_GROUP["DDDDD_WRIST_R"])),
        "P": ((4, "\u4e2d\u4e0b_\u4e0b", TARGET_COUNT_BY_GROUP["DDDDD_WAIST"]),
              (9, "\u811a\u8e1d\u5de6_\u88e4\u5b50", TARGET_COUNT_BY_GROUP["DDDDD_ANKLE_L"]),
              (11, "\u811a\u8e1d\u53f3_\u88e4\u5b50", TARGET_COUNT_BY_GROUP["DDDDD_ANKLE_R"])),
        "GL": ((6, "\u624b\u5de6_\u624b", TARGET_COUNT_BY_GROUP["DDDDD_WRIST_L"]),),
        "GR": ((8, "\u624b\u53f3_\u624b", TARGET_COUNT_BY_GROUP["DDDDD_WRIST_R"]),),
        "SL": ((10, "\u811a\u8e1d\u5de6_\u978b\u5b50", TARGET_COUNT_BY_GROUP["DDDDD_ANKLE_L"]),),
        "SR": ((12, "\u811a\u8e1d\u53f3_\u978b\u5b50", TARGET_COUNT_BY_GROUP["DDDDD_ANKLE_R"]),),
    }
    suffixes = {
        "H": "\u5934\u90e8",
        "T": "\u4e0a\u8863",
        "P": "\u88e4\u5b50",
        "GL": "\u5de6\u624b\u5957",
        "GR": "\u53f3\u624b\u5957",
        "SL": "\u5de6\u978b",
        "SR": "\u53f3\u978b",
    }
    outputs = []
    for slot in ("H", "T", "GL", "GR", "P", "SL", "SR"):
        seams = bake_uv2(objects[slot], role_specs[slot])
        item = export_fbx(objects[slot], f"{label}_{slot}_{suffixes[slot]}.fbx")
        item["slot"] = slot
        item["seams"] = seams
        outputs.append(item)

    report["characters"].append({
        "character": label,
        "unbound_object": source.name,
        "bound_object": bound.name,
        "topology": topology,
        "transfers": transfers,
        "seam_centers_world": {name: list(center) for name, center in centers.items()},
        "loose_components": len(loose_parts),
        "slot_component_counts_before_join": slot_counts_before_join,
        "part_cycle_recovery": recovery_checks,
        "outputs": outputs,
    })

bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT_BLEND), copy=True)
REPORT.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
print("DDDDD_SEVEN_PART_INDEX_TRANSFER_COMPLETE=" + json.dumps({
    "blend": str(OUTPUT_BLEND),
    "report": str(REPORT),
    "fbx_count": sum(len(item["outputs"]) for item in report["characters"]),
}, ensure_ascii=True))
