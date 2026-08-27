bl_info = {
    "name": "Modular Character Seam Tool",
    "author": "Codex",
    "version": (0, 8, 3),
    "blender": (3, 6, 0),
    "location": "View3D > Sidebar > Modular Seam",
    "description": "Analyze, align and validate modular skinned-mesh boundary loops",
    "category": "Mesh",
}

import bpy
import bmesh
import json
from pathlib import Path
from mathutils import Vector


def boundary_loops(obj):
    mesh = obj.data
    boundary_edges = [e for e in mesh.edges if len(e.link_faces) == 1] if hasattr(mesh.edges[0] if mesh.edges else None, "link_faces") else []
    if not boundary_edges:
        # Mesh edge data does not expose link_faces outside bmesh; count polygon use instead.
        use = {e.index: 0 for e in mesh.edges}
        edge_keys = {tuple(sorted(e.vertices)): e.index for e in mesh.edges}
        for poly in mesh.polygons:
            verts = poly.vertices
            for i in range(len(verts)):
                idx = edge_keys.get(tuple(sorted((verts[i], verts[(i + 1) % len(verts)]))))
                if idx is not None:
                    use[idx] += 1
        boundary_edges = [mesh.edges[i] for i, count in use.items() if count == 1]
    adjacency = {}
    for edge in boundary_edges:
        a, b = edge.vertices
        adjacency.setdefault(a, []).append(b)
        adjacency.setdefault(b, []).append(a)
    loops, remaining = [], set(adjacency)
    while remaining:
        start = next(iter(remaining)); loop = [start]; previous = None; current = start
        while True:
            options = [v for v in adjacency[current] if v != previous]
            if not options:
                break
            nxt = options[0]
            if nxt == start:
                break
            if nxt in loop:
                break
            loop.append(nxt); previous, current = current, nxt
        remaining.difference_update(loop)
        if len(loop) >= 3:
            loops.append(loop)
    return loops


def largest_loop(obj):
    loops = boundary_loops(obj)
    if not loops:
        raise RuntimeError(f"{obj.name} has no open boundary loop")
    return max(loops, key=len)


def loop_center(obj, loop):
    points = world_positions(obj, loop)
    return sum(points, Vector()) / len(points)


def closest_loop_pair(moving, anchor):
    moving_loops, anchor_loops = boundary_loops(moving), boundary_loops(anchor)
    if not moving_loops or not anchor_loops:
        raise RuntimeError(f"Missing open boundary: {moving.name} or {anchor.name}")
    candidates = []
    for moving_loop in moving_loops:
        for anchor_loop in anchor_loops:
            distance = (loop_center(moving, moving_loop) - loop_center(anchor, anchor_loop)).length
            count_penalty = abs(len(moving_loop) - len(anchor_loop)) * 1000.0
            candidates.append((count_penalty + distance, moving_loop, anchor_loop, distance))
    _, moving_loop, anchor_loop, distance = min(candidates, key=lambda item: item[0])
    return moving_loop, anchor_loop, distance


def world_positions(obj, indices):
    return [obj.matrix_world @ obj.data.vertices[i].co for i in indices]


def best_ring_mapping(source_points, target_points):
    count = len(source_points)
    if count != len(target_points):
        raise RuntimeError(f"Boundary vertex count differs: clothing={count}, body={len(target_points)}")
    best = None
    for reverse in (False, True):
        ring = list(reversed(target_points)) if reverse else target_points
        for shift in range(count):
            error = sum((source_points[i] - ring[(i + shift) % count]).length_squared for i in range(count))
            if best is None or error < best[0]:
                best = (error, reverse, shift)
    _, reverse, shift = best
    indices = list(range(count))
    if reverse:
        indices.reverse()
    return [indices[(i + shift) % count] for i in range(count)]


def selected_pair(context):
    meshes = [obj for obj in context.selected_objects if obj.type == 'MESH']
    if len(meshes) != 2 or context.active_object not in meshes:
        raise RuntimeError("Select exactly two mesh objects; active object is the body/target")
    target = context.active_object
    source = meshes[0] if meshes[1] == target else meshes[1]
    return source, target


def seam_data(context):
    source, target = selected_pair(context)
    source_loop, target_loop = largest_loop(source), largest_loop(target)
    source_points, target_points = world_positions(source, source_loop), world_positions(target, target_loop)
    mapping = best_ring_mapping(source_points, target_points)
    return source, target, source_loop, target_loop, mapping


def pair_data(moving, anchor):
    moving_loop, anchor_loop, center_distance = closest_loop_pair(moving, anchor)
    moving_points, anchor_points = world_positions(moving, moving_loop), world_positions(anchor, anchor_loop)
    mapping = best_ring_mapping(moving_points, anchor_points)
    return moving_loop, anchor_loop, mapping, center_distance


def snap_pair(moving, anchor):
    moving_loop, anchor_loop, mapping, _ = pair_data(moving, anchor)
    inverse = moving.matrix_world.inverted()
    for i, moving_index in enumerate(moving_loop):
        moving.data.vertices[moving_index].co = inverse @ (anchor.matrix_world @ anchor.data.vertices[anchor_loop[mapping[i]]].co)
    moving.data.update()
    return len(moving_loop)


def copy_pair_weights(moving, anchor):
    moving_loop, anchor_loop, mapping, _ = pair_data(moving, anchor)
    for i, moving_index in enumerate(moving_loop):
        anchor_vertex = anchor.data.vertices[anchor_loop[mapping[i]]]
        weights = [(anchor.vertex_groups[g.group].name, g.weight) for g in anchor_vertex.groups]
        for group in moving.vertex_groups:
            group.remove([moving_index])
        for name, weight in weights:
            group = moving.vertex_groups.get(name) or moving.vertex_groups.new(name=name)
            group.add([moving_index], weight, 'REPLACE')
    return len(moving_loop)


def validate_pair(moving, anchor, tolerance):
    moving_loop, anchor_loop, mapping, center_distance = pair_data(moving, anchor)
    moving_points, anchor_points = world_positions(moving, moving_loop), world_positions(anchor, anchor_loop)
    errors = [(moving_points[i] - anchor_points[mapping[i]]).length for i in range(len(moving_loop))]
    maximum, average = max(errors), sum(errors) / len(errors)
    return {
        "moving": moving.name, "anchor": anchor.name, "moving_count": len(moving_loop),
        "anchor_count": len(anchor_loop), "center_distance": center_distance,
        "maximum": maximum, "average": average, "pass": maximum <= tolerance,
    }


def three_parts(context):
    scene = context.scene
    head, upper, lower = scene.modseam_head, scene.modseam_upper, scene.modseam_lower
    if not head or not upper or not lower:
        raise RuntimeError("Assign all three objects: head, upper body and lower body")
    if any(obj.type != 'MESH' for obj in (head, upper, lower)):
        raise RuntimeError("All three slots must contain mesh objects")
    if len({head.as_pointer(), upper.as_pointer(), lower.as_pointer()}) != 3:
        raise RuntimeError("The three slots must use different objects")
    return head, upper, lower


def format_pair(label, result):
    state = "PASS" if result["pass"] else "FAIL"
    return (f"{label} {state}: {result['moving_count']}/{result['anchor_count']} verts, "
            f"max={result['maximum']:.8f}m, avg={result['average']:.8f}m")


PREVIEW_COLLECTION = "MODSEAM_PREVIEW"
WORK_COLLECTION_PREFIX = "MODSEAM_WORK_"
SEAM_ROLES = (
    ("上中_上", "上中_上（头部下口）", ""),
    ("上中_中", "上中_中（上衣领口）", ""),
    ("中下_中", "中下_中（上衣腰口）", ""),
    ("中下_下", "中下_下（裤子腰口）", ""),
    ("手左_上衣", "手左_上衣（左袖口）", ""),
    ("手左_手", "手左_手（左手套口）", ""),
    ("手右_上衣", "手右_上衣（右袖口）", ""),
    ("手右_手", "手右_手（右手套口）", ""),
    ("脚踝左_裤子", "脚踝左_裤子（左裤脚口）", ""),
    ("脚踝左_鞋子", "脚踝左_鞋子（左鞋口）", ""),
    ("脚踝右_裤子", "脚踝右_裤子（右裤脚口）", ""),
    ("脚踝右_鞋子", "脚踝右_鞋子（右鞋口）", ""),
)
SEAM_ROLE_IDS = {item[0]:index+1 for index,item in enumerate(SEAM_ROLES)}
SEAM_PAIRS = {
    "上中": ("上中_上", "上中_中"),
    "中下": ("中下_中", "中下_下"),
    "手左": ("手左_上衣", "手左_手"),
    "手右": ("手右_上衣", "手右_手"),
    "脚踝左": ("脚踝左_裤子", "脚踝左_鞋子"),
    "脚踝右": ("脚踝右_裤子", "脚踝右_鞋子"),
}


def mesh_components(obj):
    """Return connected vertex components without modifying the mesh."""
    bm = bmesh.new(); bm.from_mesh(obj.data); bm.verts.ensure_lookup_table()
    remaining = set(bm.verts); components = []
    while remaining:
        seed = next(iter(remaining)); stack = [seed]; vertices = set()
        while stack:
            vertex = stack.pop()
            if vertex in vertices: continue
            vertices.add(vertex)
            stack.extend(other for edge in vertex.link_edges for other in edge.verts if other not in vertices)
        remaining.difference_update(vertices)
        faces = {face for vertex in vertices for face in vertex.link_faces}
        points = [obj.matrix_world @ vertex.co for vertex in vertices]
        minimum = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
        maximum = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
        components.append({
            "indices": {vertex.index for vertex in vertices}, "vertices": len(vertices), "faces": len(faces),
            "min": minimum, "max": maximum, "center": (minimum + maximum) * 0.5,
            "size": maximum - minimum,
        })
    bm.free()
    return sorted(components, key=lambda item: item["vertices"], reverse=True)


def box_outline(name, minimum, maximum, material, collection, bevel=0.001):
    x0,y0,z0=minimum; x1,y1,z1=maximum
    segments=[((x0,y0,z0),(x1,y0,z0)),((x1,y0,z0),(x1,y1,z0)),((x1,y1,z0),(x0,y1,z0)),((x0,y1,z0),(x0,y0,z0)),
              ((x0,y0,z1),(x1,y0,z1)),((x1,y0,z1),(x1,y1,z1)),((x1,y1,z1),(x0,y1,z1)),((x0,y1,z1),(x0,y0,z1)),
              ((x0,y0,z0),(x0,y0,z1)),((x1,y0,z0),(x1,y0,z1)),((x1,y1,z0),(x1,y1,z1)),((x0,y1,z0),(x0,y1,z1))]
    points=[]
    for a,b in segments: points.extend((Vector(a),Vector(b)))
    curve=bpy.data.curves.new(name,'CURVE');curve.dimensions='3D';curve.bevel_depth=bevel;curve.bevel_resolution=1
    for a,b in zip(points[::2],points[1::2]):
        spline=curve.splines.new('POLY');spline.points.add(1);spline.points[0].co=(*a,1);spline.points[1].co=(*b,1)
    obj=bpy.data.objects.new(name,curve);collection.objects.link(obj);obj.data.materials.append(material);obj.show_in_front=True
    return obj


def crossed_faces_at_world_z(obj, z, component_indices=None):
    world = [obj.matrix_world @ vertex.co for vertex in obj.data.vertices]
    result=[]
    for polygon in obj.data.polygons:
        if component_indices is not None and not any(index in component_indices for index in polygon.vertices): continue
        offsets=[world[index].z-z for index in polygon.vertices]
        if min(offsets)<-1e-7 and max(offsets)>1e-7: result.append(polygon.index)
    return result


def ordered_selected_boundary(bm):
    edges=[edge for edge in bm.edges if edge.select]
    if len(edges)<3:raise RuntimeError("Select one complete boundary edge loop in Edit Mode")
    if any(not edge.is_boundary for edge in edges):raise RuntimeError("Selected edges must all be open boundary edges")
    adjacency={}
    for edge in edges:
        a,b=edge.verts;adjacency.setdefault(a,[]).append(b);adjacency.setdefault(b,[]).append(a)
    if any(len(items)!=2 for items in adjacency.values()):raise RuntimeError("Selection must be one closed, non-branching loop")
    start=max(adjacency,key=lambda v:(v.co.x,-v.co.y));first=min(adjacency[start],key=lambda v:v.co.y)
    order=[start];previous,current=start,first
    while current!=start:
        order.append(current);options=[v for v in adjacency[current] if v!=previous]
        if not options or len(order)>len(adjacency):raise RuntimeError("Could not order selected boundary loop")
        previous,current=current,options[0]
    if len(order)!=len(adjacency):raise RuntimeError("Selection contains more than one loop")
    return order


def edge_uv_pair(edge, first, second, uv_layer):
    if not edge.link_faces:return Vector((0,0)),Vector((1,0))
    face=edge.link_faces[0];values={}
    for loop in face.loops:
        if loop.vert in (first,second):values[loop.vert]=loop[uv_layer].uv.copy()
    return values.get(first,Vector((0,0))),values.get(second,Vector((1,0)))


def group_vertex_indices(obj, name, threshold=0.5):
    group=obj.vertex_groups.get(name)
    if group is None:return set()
    return {v.index for v in obj.data.vertices if any(ref.group==group.index and ref.weight>threshold for ref in v.groups)}


def automatic_seam_candidate(obj, role, scene):
    region_name={
        '上中_上':'REGION_HEAD','上中_中':'REGION_UPPER',
        '中下_中':'REGION_UPPER','中下_下':'REGION_LOWER',
    }.get(role)
    region=group_vertex_indices(obj,region_name) if region_name else set();candidates=[]
    for loop in boundary_loops(obj):
        allowed=set(loop);adj={i:[] for i in loop}
        for edge in obj.data.edges:
            a,b=edge.vertices
            if a in allowed and b in allowed:adj[a].append(b);adj[b].append(a)
        if not loop or any(len(items)!=2 for items in adj.values()):continue
        points=world_positions(obj,loop);center=sum(points,Vector())/len(points);region_ratio=len(allowed&region)/len(allowed) if region else 0.0
        size_x=max(p.x for p in points)-min(p.x for p in points);size_y=max(p.y for p in points)-min(p.y for p in points)
        region_penalty=(1.0-region_ratio)*2.0 if region else 0.0
        if role.startswith('上中'):
            target=scene.modseam_neck_z;distance=abs(center.z-target);score=distance*8.0+abs(center.x)*4.0+region_penalty
        elif role.startswith('中下'):
            target=scene.modseam_waist_z;distance=abs(center.z-target);score=distance*8.0+abs(center.x)+region_penalty
        elif role.startswith('手'):
            side=1.0 if '左' in role else -1.0;target=side*abs(scene.modseam_wrist_x);distance=abs(center.x-target)
            score=distance*8.0+max(0.0,-side*center.x)*20.0
        elif role.startswith('脚'):
            side=1.0 if '左' in role else -1.0;target=scene.modseam_ankle_z;distance=abs(center.z-target)
            score=distance*8.0+max(0.0,-side*center.x)*20.0
        else:raise RuntimeError(f"{role}: no automatic locator is defined")
        candidates.append((score,loop,center,region_ratio,size_x,size_y,target,distance))
    if not candidates:raise RuntimeError(f"{role}: no closed boundary candidate found")
    score,loop,center,region_ratio,size_x,size_y,target,distance=min(candidates,key=lambda item:item[0])
    if region and region_ratio<.8:raise RuntimeError(f"{role}: best candidate has only {region_ratio:.0%} membership in {region_name}; manual group required")
    if distance>.08:raise RuntimeError(f"{role}: best candidate is {distance:.4f}m from its target plane; manual group required")
    return loop,{'score':score,'center':tuple(center),'region_ratio':region_ratio,'size_x':size_x,'size_y':size_y,'target':target,'distance':distance}


def ordered_group_cycle(obj, name):
    indices=group_vertex_indices(obj,name)
    if len(indices)<3:raise RuntimeError(f"{name}: vertex group missing or has fewer than 3 vertices")
    bm=bmesh.new();bm.from_mesh(obj.data);bm.verts.ensure_lookup_table();adj={i:[] for i in indices}
    for edge in bm.edges:
        a,b=edge.verts[0].index,edge.verts[1].index
        if a in indices and b in indices:adj[a].append(b);adj[b].append(a)
    if any(len(items)!=2 for items in adj.values()):
        histogram={degree:sum(1 for items in adj.values() if len(items)==degree) for degree in sorted({len(items) for items in adj.values()})};bm.free();raise RuntimeError(f"{name}: not a single closed cycle; degree histogram={histogram}")
    start=max(indices,key=lambda i:((obj.matrix_world@bm.verts[i].co).x,-(obj.matrix_world@bm.verts[i].co).y));first=min(adj[start],key=lambda i:(obj.matrix_world@bm.verts[i].co).y)
    order=[start];previous,current=start,first
    while current!=start:
        order.append(current);options=[i for i in adj[current] if i!=previous]
        if not options or len(order)>len(indices):bm.free();raise RuntimeError(f"{name}: cycle traversal failed")
        previous,current=current,options[0]
    bm.free()
    if len(order)!=len(indices):raise RuntimeError(f"{name}: contains multiple cycles")
    return order


def resolve_seam_source(obj, role, scene):
    """Resolve one seam without silently replacing a user's formal group."""
    mode=scene.modseam_seam_source_mode;manual=obj.vertex_groups.get(role)
    if mode!='AUTO' and manual is not None:
        try:return role,ordered_group_cycle(obj,role),'manual'
        except Exception as exc:raise RuntimeError(f"{role}: manual group exists but is invalid; automatic fallback was blocked ({exc})")
    if mode=='MANUAL':raise RuntimeError(f"{role}: manual group is required")
    indices,details=automatic_seam_candidate(obj,role,scene);name=role+'_自动候选'
    group=obj.vertex_groups.get(name) or obj.vertex_groups.new(name=name)
    group.remove(range(len(obj.data.vertices)));group.add(indices,1.0,'REPLACE')
    return name,ordered_group_cycle(obj,name),'automatic fallback'


def interface_pair_for_role(role):
    for pair in SEAM_PAIRS.values():
        if role in pair:return pair
    raise RuntimeError(f"{role}: no interface pair is defined")


def refine_seam_group_in_place(obj, source_group_name, role, target):
    """Add seam points by splitting the longest existing boundary edge and its one adjacent face.

    This deliberately creates no offset ring and performs no extrusion.  Each inserted point
    stays on the original boundary edge, and the adjacent existing face is locally cut to a
    pre-existing interior vertex.
    """
    source=ordered_group_cycle(obj,source_group_name);n=len(source)
    if target<3:raise RuntimeError("Target count must be at least 3")
    if target<n:raise RuntimeError(f"In-place longest-edge refinement only adds points; current={n}, target={target}")
    mesh=obj.data;bm=bmesh.new();bm.from_mesh(mesh);bm.verts.ensure_lookup_table();bm.edges.ensure_lookup_table()
    deform=bm.verts.layers.deform.active;uv_layers=list(bm.loops.layers.uv.values())
    armature=deform_armature(obj);bone_names={bone.name for bone in armature.data.bones} if armature else set()
    bone_group_indices={group.index for group in obj.vertex_groups if group.name in bone_names}
    source_group=obj.vertex_groups.get(source_group_name)
    if source_group is None:bm.free();raise RuntimeError(f"Missing seam group {source_group_name}")
    seam={bm.verts[i] for i in source};cuts=[]
    try:
        while len(seam)<target:
            candidates=[]
            for edge in bm.edges:
                if edge.verts[0] not in seam or edge.verts[1] not in seam:continue
                if len(edge.link_faces)!=1:continue
                length=((obj.matrix_world@edge.verts[0].co)-(obj.matrix_world@edge.verts[1].co)).length
                candidates.append((length,-min(edge.verts[0].index,edge.verts[1].index),edge))
            if not candidates:raise RuntimeError("No single-face seam edge is available for in-place refinement")
            length,_tie,edge=max(candidates,key=lambda item:(item[0],item[1]));a,b=edge.verts;face=edge.link_faces[0]
            if len(face.verts)<3:raise RuntimeError("Adjacent seam face is invalid")
            opposite=[v for v in face.verts if v not in {a,b}]
            if not opposite:raise RuntimeError("Adjacent face has no existing opposite vertex")
            midpoint=(a.co+b.co)*.5
            opposite.sort(key=lambda v:(((obj.matrix_world@v.co)-(obj.matrix_world@midpoint)).length,v.index))
            destination=opposite[0]
            weights={}
            if deform is not None:
                for gi,w in a[deform].items():
                    if gi in bone_group_indices:weights[gi]=weights.get(gi,0.0)+w*.5
                for gi,w in b[deform].items():
                    if gi in bone_group_indices:weights[gi]=weights.get(gi,0.0)+w*.5
            _new_edge,new_vertex=bmesh.utils.edge_split(edge,a,.5)
            if deform is not None:
                new_vertex[deform].clear();total=sum(weights.values())
                for gi,w in weights.items():new_vertex[deform][gi]=w/max(total,1e-12)
            for loop in new_vertex.link_loops:
                for uv_layer in uv_layers:
                    loop[uv_layer].uv=(loop.link_loop_prev[uv_layer].uv+loop.link_loop_next[uv_layer].uv)*.5
            neighbours={v for linked_edge in new_vertex.link_edges for v in linked_edge.verts if v is not new_vertex}
            if destination not in neighbours:
                result=bmesh.ops.connect_verts(bm,verts=[new_vertex,destination],check_degenerate=True)
                if not result.get('edges'):raise RuntimeError("Could not cut the adjacent existing face toward its interior-ring vertex")
            seam.add(new_vertex);cuts.append({'length':length,'to':destination.index})
        bm.verts.index_update();bm.verts.ensure_lookup_table();adjacency={v:[] for v in seam}
        for edge in bm.edges:
            a,b=edge.verts
            if a in seam and b in seam:adjacency[a].append(b);adjacency[b].append(a)
        if any(len(items)!=2 for items in adjacency.values()):
            histogram={degree:sum(1 for items in adjacency.values() if len(items)==degree) for degree in set(map(len,adjacency.values()))}
            raise RuntimeError(f"Refined seam is not one closed cycle: {histogram}")
        start=max(seam,key=lambda v:((obj.matrix_world@v.co).x,-(obj.matrix_world@v.co).y));first=min(adjacency[start],key=lambda v:(obj.matrix_world@v.co).y)
        final_order=[start];previous,current=start,first
        while current is not start:
            final_order.append(current);choices=[v for v in adjacency[current] if v is not previous]
            if not choices or len(final_order)>len(seam):raise RuntimeError("Refined seam traversal failed")
            previous,current=current,choices[0]
        if len(final_order)!=target:raise RuntimeError(f"Refined seam count mismatch: {len(final_order)} != {target}")
        final_indices=[v.index for v in final_order];bm.to_mesh(mesh)
    finally:bm.free()
    mesh.update();source_group=obj.vertex_groups.get(source_group_name);source_group.remove(range(len(mesh.vertices)));source_group.add(final_indices,1.0,'REPLACE')
    target_group=obj.vertex_groups.get(role+'_目标') or obj.vertex_groups.new(name=role+'_目标');target_group.remove(range(len(mesh.vertices)));target_group.add(final_indices,1.0,'REPLACE')
    role_attr=ensure_int_attribute(mesh,'modseam_role');order_attr=ensure_int_attribute(mesh,'modseam_order');role_id=SEAM_ROLE_IDS[role]
    for item in role_attr.data:
        if item.value==role_id:item.value=0
    for order_index,vertex_index in enumerate(final_indices):role_attr.data[vertex_index].value=role_id;order_attr.data[vertex_index].value=order_index
    return {'source_count':n,'target_count':target,'cuts':cuts,'target_group':role+'_目标','order':final_indices}


def snap_order_to_targets(obj, order, target_points):
    if len(order)!=len(target_points):raise RuntimeError(f"Target count differs: seam={len(order)}, target={len(target_points)}")
    current=world_positions(obj,order);mapping=best_ring_mapping(current,target_points);inverse=obj.matrix_world.inverted()
    for source_index,target_index in enumerate(mapping):obj.data.vertices[order[source_index]].co=inverse@target_points[target_index]
    obj.data.update()
    return mapping


def write_mapped_order(obj, order, mapping, role):
    order_attribute=ensure_int_attribute(obj.data,'modseam_order');role_attribute=ensure_int_attribute(obj.data,'modseam_role');role_id=SEAM_ROLE_IDS[role]
    for source_index,target_index in enumerate(mapping):
        vertex_index=order[source_index];order_attribute.data[vertex_index].value=target_index;role_attribute.data[vertex_index].value=role_id


def force_standard_pair_plane(scene, pair_key, point):
    result=point.copy()
    if pair_key=='上中':result.z=scene.modseam_neck_z
    elif pair_key=='中下':result.z=scene.modseam_waist_z
    elif pair_key=='手左':result.x=abs(scene.modseam_wrist_x)
    elif pair_key=='手右':result.x=-abs(scene.modseam_wrist_x)
    elif pair_key.startswith('脚踝'):result.z=scene.modseam_ankle_z
    return result


def ensure_int_attribute(mesh,name):
    old=mesh.attributes.get(name)
    if old and (old.domain!='POINT' or old.data_type!='INT' or len(old.data)!=len(mesh.vertices)):mesh.attributes.remove(old);old=None
    return old or mesh.attributes.new(name=name,type='INT',domain='POINT')


def resample_cycle_world(obj, order, count):
    points=world_positions(obj,order);arc=[0.0]
    for i in range(1,len(points)):arc.append(arc[-1]+(points[i]-points[i-1]).length)
    perimeter=arc[-1]+(points[0]-points[-1]).length;result=[]
    for j in range(count):
        distance=j*perimeter/count
        for i in range(len(points)):
            start=arc[i];end=arc[i+1] if i+1<len(points) else perimeter
            if start<=distance<=end:
                result.append(points[i].lerp(points[(i+1)%len(points)],(distance-start)/max(end-start,1e-12)));break
    return result


def append_strip_to_targets(obj, role, target_points):
    source=ordered_group_cycle(obj,role);n=len(source);target=len(target_points);mesh=obj.data
    source_world=world_positions(obj,source);arc=[0.0]
    for i in range(1,n):arc.append(arc[-1]+(source_world[i]-source_world[i-1]).length)
    perimeter=arc[-1]+(source_world[0]-source_world[-1]).length
    samples=[]
    for j in range(target):
        distance=j*perimeter/target
        for i in range(n):
            start=arc[i];end=arc[i+1] if i+1<n else perimeter
            if start<=distance<=end:samples.append((i,(i+1)%n,(distance-start)/max(end-start,1e-12)));break
    bm=bmesh.new();bm.from_mesh(mesh);bm.verts.ensure_lookup_table();deform=bm.verts.layers.deform.active;uv=bm.loops.layers.uv.active or bm.loops.layers.uv.new('UVMap');old=[bm.verts[i] for i in source];inv=obj.matrix_world.inverted();new=[]
    for point,(a,b,factor) in zip(target_points,samples):
        vertex=bm.verts.new(inv@point)
        if deform is not None:
            weights={}
            for gi,w in old[a][deform].items():weights[gi]=weights.get(gi,0)+w*(1-factor)
            for gi,w in old[b][deform].items():weights[gi]=weights.get(gi,0)+w*factor
            total=sum(weights.values())
            for gi,w in weights.items():vertex[deform][gi]=w/max(total,1e-12)
        new.append(vertex)
    i=j=0;faces=[]
    while i<n or j<target:
        ni=(i+1)/n if i<n else 2.0;nj=(j+1)/target if j<target else 2.0;a=old[i%n];b=new[j%target]
        if abs(ni-nj)<1e-10:face=bm.faces.new((a,old[(i+1)%n],new[(j+1)%target],b));i+=1;j+=1
        elif ni<nj:face=bm.faces.new((a,old[(i+1)%n],b));i+=1
        else:face=bm.faces.new((a,new[(j+1)%target],b));j+=1
        faces.append(face)
    for face in faces:
        for loop in face.loops:
            if loop.vert in new:loop[uv].uv=(new.index(loop.vert)/target,bpy.context.scene.modseam_uv_extend_step)
            else:loop[uv].uv=(old.index(loop.vert)/n,0.0)
    bm.to_mesh(mesh);bm.free();mesh.update();new_indices=list(range(len(mesh.vertices)-target,len(mesh.vertices)));group_name=role+'_目标';group=obj.vertex_groups.get(group_name) or obj.vertex_groups.new(name=group_name);group.remove(list(range(len(mesh.vertices))));group.add(new_indices,1,'REPLACE')
    role_attr=ensure_int_attribute(mesh,'modseam_role');order_attr=ensure_int_attribute(mesh,'modseam_order');role_id=SEAM_ROLE_IDS[role]
    for order_index,vertex_index in enumerate(new_indices):role_attr.data[vertex_index].value=role_id;order_attr.data[vertex_index].value=order_index
    return {'source_count':n,'target_count':target,'added_faces':len(faces),'target_group':group_name}


def deform_armature(obj):
    for modifier in obj.modifiers:
        if modifier.type=='ARMATURE' and modifier.object:return modifier.object
    if obj.parent and obj.parent.type=='ARMATURE':return obj.parent
    return None


def reference_bone(armature, preferred):
    if not armature:return None
    for name in (preferred,'mixamorig:Hips','Hips','mixamorig:Spine','Spine'):
        bone=armature.data.bones.get(name)
        if bone:return bone
    return None


def points_to_reference(obj, points, bone_name):
    armature=deform_armature(obj);bone=reference_bone(armature,bone_name)
    if armature and bone:
        inverse=bone.matrix_local.inverted()@armature.matrix_world.inverted()
        return [inverse@point for point in points],'BONE',bone.name
    if armature:
        inverse=armature.matrix_world.inverted();return [inverse@point for point in points],'ARMATURE',''
    inverse=obj.matrix_world.inverted();return [inverse@point for point in points],'OBJECT',''


def points_from_reference(obj, coordinates, space, bone_name):
    armature=deform_armature(obj);bone=reference_bone(armature,bone_name)
    if space=='BONE' and armature and bone:return [armature.matrix_world@bone.matrix_local@Vector(point) for point in coordinates]
    if space in {'BONE','ARMATURE'} and armature:return [armature.matrix_world@Vector(point) for point in coordinates]
    return [obj.matrix_world@Vector(point) for point in coordinates]


def tracked_group_order(obj, group_name):
    indices=group_vertex_indices(obj,group_name)
    if not indices:raise RuntimeError(f"Missing group {group_name}")
    attribute=obj.data.attributes.get('modseam_order')
    if attribute and attribute.domain=='POINT':
        values=[(attribute.data[i].value,i) for i in indices]
        if len({value for value,_ in values})==len(indices):return [i for _,i in sorted(values)]
    return ordered_group_cycle(obj,group_name)


def align_interface_pair_order(obj, anchor_role, moving_role):
    anchor_name=anchor_role+'_目标' if obj.vertex_groups.get(anchor_role+'_目标') else anchor_role
    moving_name=moving_role+'_目标' if obj.vertex_groups.get(moving_role+'_目标') else moving_role
    anchor=ordered_group_cycle(obj,anchor_name);moving=ordered_group_cycle(obj,moving_name)
    if len(anchor)!=len(moving):raise RuntimeError(f"Pair count differs: {anchor_name}={len(anchor)}, {moving_name}={len(moving)}")
    anchor_points=world_positions(obj,anchor);moving_points=world_positions(obj,moving);mapping=best_ring_mapping(anchor_points,moving_points)
    order_attribute=ensure_int_attribute(obj.data,'modseam_order');role_attribute=ensure_int_attribute(obj.data,'modseam_role')
    for order_index,moving_order_index in enumerate(mapping):
        vertex_index=moving[moving_order_index];order_attribute.data[vertex_index].value=order_index;role_attribute.data[vertex_index].value=SEAM_ROLE_IDS[moving_role]
    errors=[(anchor_points[i]-moving_points[mapping[i]]).length for i in range(len(anchor))]
    return {'count':len(anchor),'maximum':max(errors),'average':sum(errors)/len(errors)}


def template_text_name(template_id):return 'MODSEAM_TEMPLATE_'+template_id


def load_template(template_id):
    text=bpy.data.texts.get(template_text_name(template_id))
    if not text:raise RuntimeError(f"Template {template_id} is not stored in this blend")
    return json.loads(text.as_string())


def preview_collection():
    old = bpy.data.collections.get(PREVIEW_COLLECTION)
    if old:
        for obj in list(old.objects):
            bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.collections.remove(old)
    collection = bpy.data.collections.new(PREVIEW_COLLECTION)
    bpy.context.scene.collection.children.link(collection)
    return collection


def preview_material(name, color):
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.diffuse_color = (*color, 1.0)
    material.use_nodes = True
    principled = material.node_tree.nodes.get("Principled BSDF")
    if principled:
        principled.inputs["Base Color"].default_value = (*color, 1.0)
        principled.inputs["Emission"].default_value = (*color, 1.0)
        principled.inputs["Emission Strength"].default_value = 2.5
    return material


def curve_object(name, points, material, collection, cyclic=True, bevel=0.0015):
    curve = bpy.data.curves.new(name, 'CURVE'); curve.dimensions = '3D'; curve.bevel_depth = bevel; curve.bevel_resolution = 2
    spline = curve.splines.new('POLY'); spline.points.add(len(points) - 1)
    for item, point in zip(spline.points, points): item.co = (*point, 1.0)
    spline.use_cyclic_u = cyclic
    obj = bpy.data.objects.new(name, curve); collection.objects.link(obj); obj.data.materials.append(material)
    obj.show_in_front = True
    return obj


def create_plane_outline(name, z, extent, material, collection):
    x, y = extent
    points = [Vector((-x, -y, z)), Vector((x, -y, z)), Vector((x, y, z)), Vector((-x, y, z))]
    return curve_object(name, points, material, collection, True, 0.0008)


def loop_preview(obj, plane_z, band, tolerance, label, collection, materials):
    candidates = []
    for index, loop in enumerate(boundary_loops(obj)):
        points = world_positions(obj, loop)
        center_z = sum(point.z for point in points) / len(points)
        if abs(center_z - plane_z) > band: continue
        maximum = max(abs(point.z - plane_z) for point in points)
        if maximum <= tolerance: state, material = "PASS", materials["green"]
        elif maximum <= tolerance * 5: state, material = "OFFSET", materials["orange"]
        else: state, material = "FAIL", materials["red"]
        curve_object(f"{label}_{index}_{state}_{len(loop)}v", points, material, collection, True)
        candidates.append({"vertices": len(loop), "center_z": center_z, "max_plane_error": maximum, "state": state})
    return sorted(candidates, key=lambda item: abs(item["center_z"] - plane_z))


class MODSEAM_OT_analyze(bpy.types.Operator):
    bl_idname = "modseam.analyze"
    bl_label = "Analyze Boundary"
    bl_options = {'REGISTER'}

    def execute(self, context):
        try:
            source, target = selected_pair(context)
            sl, tl = largest_loop(source), largest_loop(target)
            context.scene.modseam_report = f"Clothing {source.name}: {len(sl)} verts | Body {target.name}: {len(tl)} verts | " + ("compatible" if len(sl) == len(tl) else "topology mismatch")
            self.report({'INFO'}, context.scene.modseam_report)
            return {'FINISHED'}
        except Exception as exc:
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class MODSEAM_OT_snap(bpy.types.Operator):
    bl_idname = "modseam.snap"
    bl_label = "Snap Clothing Seam"
    bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        try:
            source, target, sl, tl, mapping = seam_data(context)
            inv = source.matrix_world.inverted()
            for i, source_index in enumerate(sl):
                source.data.vertices[source_index].co = inv @ (target.matrix_world @ target.data.vertices[tl[mapping[i]]].co)
            source.data.update()
            context.scene.modseam_report = f"Snapped {len(sl)} clothing seam vertices exactly to body seam"
            self.report({'INFO'}, context.scene.modseam_report); return {'FINISHED'}
        except Exception as exc:
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class MODSEAM_OT_weights(bpy.types.Operator):
    bl_idname = "modseam.copy_weights"
    bl_label = "Copy Boundary Weights"
    bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        try:
            source, target, sl, tl, mapping = seam_data(context)
            for i, source_index in enumerate(sl):
                target_vertex = target.data.vertices[tl[mapping[i]]]
                weights = [(target.vertex_groups[g.group].name, g.weight) for g in target_vertex.groups]
                for group in source.vertex_groups:
                    group.remove([source_index])
                for name, weight in weights:
                    group = source.vertex_groups.get(name) or source.vertex_groups.new(name=name)
                    group.add([source_index], weight, 'REPLACE')
            context.scene.modseam_report = f"Copied bone weights for {len(sl)} boundary vertices"
            self.report({'INFO'}, context.scene.modseam_report); return {'FINISHED'}
        except Exception as exc:
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class MODSEAM_OT_validate(bpy.types.Operator):
    bl_idname = "modseam.validate"
    bl_label = "Validate Seam"
    bl_options = {'REGISTER'}

    def execute(self, context):
        try:
            source, target, sl, tl, mapping = seam_data(context)
            sp, tp = world_positions(source, sl), world_positions(target, tl)
            errors = [(sp[i] - tp[mapping[i]]).length for i in range(len(sl))]
            maximum, average = max(errors), sum(errors) / len(errors)
            tolerance = context.scene.modseam_tolerance
            ok = maximum <= tolerance
            context.scene.modseam_report = f"Seam {'PASS' if ok else 'FAIL'} | verts={len(sl)} | max={maximum:.8f} m | avg={average:.8f} m"
            self.report({'INFO'} if ok else {'WARNING'}, context.scene.modseam_report)
            return {'FINISHED'}
        except Exception as exc:
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class MODSEAM_OT_analyze_three(bpy.types.Operator):
    bl_idname = "modseam.analyze_three"
    bl_label = "Analyze Three Parts"
    bl_options = {'REGISTER'}

    def execute(self, context):
        try:
            head, upper, lower = three_parts(context)
            tolerance = context.scene.modseam_tolerance
            top = validate_pair(head, upper, tolerance)
            bottom = validate_pair(lower, upper, tolerance)
            context.scene.modseam_top_report = format_pair("Head/Upper", top)
            context.scene.modseam_bottom_report = format_pair("Upper/Lower", bottom)
            context.scene.modseam_report = "Three-part topology compatible" if top["moving_count"] == top["anchor_count"] and bottom["moving_count"] == bottom["anchor_count"] else "Three-part topology mismatch"
            self.report({'INFO'}, context.scene.modseam_report); return {'FINISHED'}
        except Exception as exc:
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class MODSEAM_OT_repair_three(bpy.types.Operator):
    bl_idname = "modseam.repair_three"
    bl_label = "Align + Copy Weights"
    bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        try:
            head, upper, lower = three_parts(context)
            head_count = snap_pair(head, upper)
            lower_count = snap_pair(lower, upper)
            copy_pair_weights(head, upper)
            copy_pair_weights(lower, upper)
            context.scene.modseam_report = f"Aligned and weighted: head={head_count}, lower={lower_count} boundary vertices"
            self.report({'INFO'}, context.scene.modseam_report); return {'FINISHED'}
        except Exception as exc:
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class MODSEAM_OT_validate_three(bpy.types.Operator):
    bl_idname = "modseam.validate_three"
    bl_label = "Validate Three-Part Result"
    bl_options = {'REGISTER'}

    def execute(self, context):
        try:
            head, upper, lower = three_parts(context)
            tolerance = context.scene.modseam_tolerance
            top = validate_pair(head, upper, tolerance)
            bottom = validate_pair(lower, upper, tolerance)
            context.scene.modseam_top_report = format_pair("Head/Upper", top)
            context.scene.modseam_bottom_report = format_pair("Upper/Lower", bottom)
            passed = top["pass"] and bottom["pass"]
            context.scene.modseam_report = "THREE-PART PASS" if passed else "THREE-PART FAIL"
            self.report({'INFO'} if passed else {'WARNING'}, context.scene.modseam_report)
            return {'FINISHED'}
        except Exception as exc:
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class MODSEAM_OT_preview_state(bpy.types.Operator):
    bl_idname = "modseam.preview_state"
    bl_label = "Show Cut / Seam State"
    bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        try:
            head, upper, lower = three_parts(context)
            scene = context.scene; collection = preview_collection()
            materials = {
                "green": preview_material("MODSEAM_PASS", (0.05, 1.0, 0.15)),
                "orange": preview_material("MODSEAM_OFFSET", (1.0, 0.35, 0.02)),
                "red": preview_material("MODSEAM_FAIL", (1.0, 0.02, 0.02)),
                "cyan": preview_material("MODSEAM_PLANE", (0.02, 0.65, 1.0)),
            }
            points = [obj.matrix_world @ vertex.co for obj in (head, upper, lower) for vertex in obj.data.vertices]
            extent_x = max(abs(point.x) for point in points) * 1.08
            extent_y = max(abs(point.y) for point in points) * 1.25
            create_plane_outline("STANDARD_NECK_PLANE", scene.modseam_neck_z, (extent_x, extent_y), materials["cyan"], collection)
            create_plane_outline("STANDARD_WAIST_PLANE", scene.modseam_waist_z, (extent_x, extent_y), materials["cyan"], collection)
            tolerance, band = scene.modseam_tolerance, scene.modseam_preview_band
            head_neck = loop_preview(head, scene.modseam_neck_z, band, tolerance, "HEAD_NECK", collection, materials)
            upper_neck = loop_preview(upper, scene.modseam_neck_z, band, tolerance, "UPPER_NECK", collection, materials)
            upper_waist = loop_preview(upper, scene.modseam_waist_z, band, tolerance, "UPPER_WAIST", collection, materials)
            lower_waist = loop_preview(lower, scene.modseam_waist_z, band, tolerance, "LOWER_WAIST", collection, materials)
            def summary(name, values):
                if not values: return f"{name}: no boundary in band"
                return f"{name}: " + ", ".join(f"{v['vertices']}v/{v['state']}/{v['max_plane_error']:.6f}m" for v in values[:6])
            scene.modseam_top_report = summary("Head", head_neck) + " | " + summary("Upper neck", upper_neck)
            scene.modseam_bottom_report = summary("Upper waist", upper_waist) + " | " + summary("Lower", lower_waist)
            scene.modseam_report = f"Preview created: {sum(map(len,(head_neck,upper_neck,upper_waist,lower_waist)))} boundary components"
            self.report({'INFO'}, scene.modseam_report); return {'FINISHED'}
        except Exception as exc:
            self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class MODSEAM_OT_clear_preview(bpy.types.Operator):
    bl_idname = "modseam.clear_preview"
    bl_label = "Clear Seam Preview"
    bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        old = bpy.data.collections.get(PREVIEW_COLLECTION)
        if old:
            for obj in list(old.objects): bpy.data.objects.remove(obj, do_unlink=True)
            bpy.data.collections.remove(old)
        context.scene.modseam_report = "Preview cleared"
        return {'FINISHED'}


class MODSEAM_OT_make_work_copy(bpy.types.Operator):
    bl_idname = "modseam.make_work_copy"
    bl_label = "Create Safe Working Copy"
    bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        selected=[obj for obj in context.selected_objects if obj.type in {'MESH','ARMATURE'}]
        if not selected:
            self.report({'ERROR'}, "Select at least one mesh or armature object"); return {'CANCELLED'}
        index=1
        while bpy.data.collections.get(f"{WORK_COLLECTION_PREFIX}{index:02d}"): index+=1
        collection=bpy.data.collections.new(f"{WORK_COLLECTION_PREFIX}{index:02d}");context.scene.collection.children.link(collection)
        mapping={}
        for obj in selected:
            clone=obj.copy();clone.data=obj.data.copy() if obj.data else None;clone.name=obj.name+"_WORK";collection.objects.link(clone);mapping[obj]=clone
        for original,clone in mapping.items():
            if original.parent in mapping:clone.parent=mapping[original.parent]
            for modifier in clone.modifiers:
                if hasattr(modifier,'object') and modifier.object in mapping:modifier.object=mapping[modifier.object]
        bpy.ops.object.select_all(action='DESELECT')
        for clone in mapping.values():clone.select_set(True)
        context.view_layer.objects.active=next((mapping[o] for o in selected if o==context.active_object),next(iter(mapping.values())))
        context.scene.modseam_report=f"Created {collection.name}: {len(mapping)} copied objects; sources unchanged"
        self.report({'INFO'},context.scene.modseam_report);return {'FINISHED'}


class MODSEAM_OT_scan_components(bpy.types.Operator):
    bl_idname = "modseam.scan_components"
    bl_label = "Scan + Highlight Components"
    bl_options = {'REGISTER','UNDO'}

    def execute(self, context):
        obj=context.scene.modseam_scan_object or context.active_object
        if not obj or obj.type!='MESH':self.report({'ERROR'},"Assign a mesh scan object");return {'CANCELLED'}
        components=mesh_components(obj);collection=preview_collection()
        colors=[(0.05,1.0,0.15),(1.0,0.35,0.02),(1.0,0.02,0.02),(0.7,0.1,1.0),(0.02,0.65,1.0)]
        for i,item in enumerate(components):
            material=preview_material(f"MODSEAM_COMPONENT_{i:02d}",colors[min(i,len(colors)-1)])
            box_outline(f"COMP_{i:02d}_{item['vertices']}v_{item['faces']}f",item['min'],item['max'],material,collection)
        scene=context.scene;scene.modseam_component_count=len(components)
        scene.modseam_component_report=" | ".join(f"#{i}: {c['vertices']}v/{c['faces']}f Z={c['min'].z:.4f}..{c['max'].z:.4f}" for i,c in enumerate(components[:8]))
        scene.modseam_report=f"{obj.name}: {len(components)} connected components; colored bounds created"
        self.report({'INFO'},scene.modseam_report);return {'FINISHED'}


class MODSEAM_OT_preview_cut_risk(bpy.types.Operator):
    bl_idname = "modseam.preview_cut_risk"
    bl_label = "Analyze Cut Plane Risk"
    bl_options = {'REGISTER','UNDO'}

    def execute(self, context):
        obj=context.scene.modseam_scan_object or context.active_object
        if not obj or obj.type!='MESH':self.report({'ERROR'},"Assign a mesh scan object");return {'CANCELLED'}
        scene=context.scene;z=scene.modseam_candidate_cut_z;components=mesh_components(obj)
        all_faces=crossed_faces_at_world_z(obj,z);component_hits=[]
        for i,item in enumerate(components):
            faces=crossed_faces_at_world_z(obj,z,item['indices'])
            if faces:component_hits.append((i,len(faces),item['vertices']))
        collection=preview_collection();cyan=preview_material('MODSEAM_CUT_PLANE',(0.02,0.65,1.0));red=preview_material('MODSEAM_CUT_HIT',(1.0,0.02,0.02))
        corners=[obj.matrix_world@Vector(c) for c in obj.bound_box];extent_x=max(abs(p.x) for p in corners)*1.1;extent_y=max(abs(p.y) for p in corners)*1.25
        create_plane_outline(f"CUT_Z_{z:.6f}",z,(extent_x,extent_y),cyan,collection)
        for i,_,_ in component_hits:box_outline(f"CUT_HIT_COMP_{i:02d}",components[i]['min'],components[i]['max'],red,collection)
        scene.modseam_cut_report=f"Z={z:.6f}: {len(all_faces)} crossed faces; components="+(", ".join(f"#{i}({faces}f/{verts}v)" for i,faces,verts in component_hits) or "none")
        scene.modseam_report=scene.modseam_cut_report
        self.report({'WARNING'} if len(component_hits)>1 else {'INFO'},scene.modseam_cut_report);return {'FINISHED'}


class MODSEAM_OT_extend_boundary(bpy.types.Operator):
    bl_idname = "modseam.extend_boundary"
    bl_label = "Extend Selected Boundary (UV Safe)"
    bl_options = {'REGISTER','UNDO'}

    def execute(self, context):
        obj=context.active_object;scene=context.scene
        if not obj or obj.type!='MESH' or obj.mode!='EDIT':
            self.report({'ERROR'},"Select a boundary loop on a WORK mesh in Edit Mode");return {'CANCELLED'}
        if not any(collection.name.startswith(WORK_COLLECTION_PREFIX) for collection in obj.users_collection):
            self.report({'ERROR'},"For safety, run Create Safe Working Copy first");return {'CANCELLED'}
        try:
            bm=bmesh.from_edit_mesh(obj.data);bm.verts.ensure_lookup_table();bm.edges.ensure_lookup_table();order=ordered_selected_boundary(bm)
            original_vertex_count=len(bm.verts);original_face_count=len(bm.faces)
            uv_layer=bm.loops.layers.uv.active or bm.loops.layers.uv.new("UVMap")
            deform=bm.verts.layers.deform.active
            center=sum((v.co for v in order),Vector())/len(order);initial=[v.co.copy() for v in order]
            radius_x=max(abs(p.x-center.x) for p in initial);radius_y=max(abs(p.y-center.y) for p in initial)
            arc=[0.0]
            for i in range(1,len(initial)):arc.append(arc[-1]+(initial[i]-initial[i-1]).length)
            perimeter=arc[-1]+(initial[0]-initial[-1]).length
            signed_area=sum((initial[i].x-center.x)*(initial[(i+1)%len(initial)].y-center.y)-(initial[(i+1)%len(initial)].x-center.x)*(initial[i].y-center.y) for i in range(len(initial)))
            direction=1.0 if signed_area>=0 else -1.0
            angle_start=__import__('math').atan2((initial[0].y-center.y)/max(radius_y,1e-12),(initial[0].x-center.x)/max(radius_x,1e-12))
            target_local=obj.matrix_world.inverted()@Vector((0,0,scene.modseam_extend_target_z))
            start_z=sum(v.co.z for v in order)/len(order);rings=max(1,scene.modseam_extend_rings);scale=scene.modseam_extend_scale
            current=order
            for ring_index in range(rings):
                factor=(ring_index+1)/rings;new=[]
                for point_index,source in enumerate(current):
                    original=initial[point_index];angle=angle_start+direction*2*__import__('math').pi*arc[point_index]/max(perimeter,1e-12)
                    scaled=Vector((center.x+(original.x-center.x)*(1+(scale-1)*factor),center.y+(original.y-center.y)*(1+(scale-1)*factor)))
                    ellipse=Vector((center.x+__import__('math').cos(angle)*radius_x*scale,center.y+__import__('math').sin(angle)*radius_y*scale))
                    blend=scene.modseam_target_shape_blend*factor;xy=scaled.lerp(ellipse,blend)
                    co=Vector((xy.x,xy.y,start_z+(target_local.z-start_z)*factor))
                    vertex=bm.verts.new(co)
                    if deform is not None:
                        for group_index,weight in source[deform].items():vertex[deform][group_index]=weight
                    new.append(vertex)
                for i in range(len(current)):
                    j=(i+1)%len(current);old_edge=bm.edges.get((current[i],current[j]));uv_a,uv_b=edge_uv_pair(old_edge,current[i],current[j],uv_layer) if old_edge else (Vector((0,0)),Vector((1,0)))
                    tangent=uv_b-uv_a;perp=Vector((-tangent.y,tangent.x));length=perp.length
                    if length>1e-12:perp.normalize()
                    perp*=scene.modseam_uv_extend_step
                    face=bm.faces.new((current[i],current[j],new[j],new[i]))
                    uv_values={current[i]:uv_a,current[j]:uv_b,new[j]:uv_b+perp,new[i]:uv_a+perp}
                    for loop in face.loops:loop[uv_layer].uv=uv_values[loop.vert]
                current=new
            for edge in bm.edges:edge.select=False
            for vertex in current:vertex.select=True
            bmesh.update_edit_mesh(obj.data,loop_triangles=False,destructive=True)
            added_vertices=len(bm.verts)-original_vertex_count;added_faces=len(bm.faces)-original_face_count
            scene.modseam_report=f"UV-safe extension: +{added_vertices} vertices, +{added_faces} quads, original faces/UV untouched"
            self.report({'INFO'},scene.modseam_report);return {'FINISHED'}
        except Exception as exc:
            self.report({'ERROR'},str(exc));return {'CANCELLED'}


class MODSEAM_OT_find_auto_seam(bpy.types.Operator):
    bl_idname='modseam.find_auto_seam';bl_label='Find Automatic Candidate';bl_options={'REGISTER','UNDO'}
    def execute(self,context):
        scene=context.scene;obj=scene.modseam_manual_object or context.active_object;role=scene.modseam_manual_role
        if not obj or obj.type!='MESH':self.report({'ERROR'},'Assign a seam mesh');return {'CANCELLED'}
        try:
            if scene.modseam_seam_source_mode=='MANUAL_FIRST' and obj.vertex_groups.get(role):
                order=ordered_group_cycle(obj,role);scene.modseam_manual_report=f"{role}: valid manual group ({len(order)}v); automatic lookup skipped"
                self.report({'INFO'},scene.modseam_manual_report);return {'FINISHED'}
            indices,details=automatic_seam_candidate(obj,role,scene);name=role+'_自动候选';group=obj.vertex_groups.get(name) or obj.vertex_groups.new(name=name);group.remove(range(len(obj.data.vertices)));group.add(indices,1.0,'REPLACE')
            scene.modseam_manual_report=f"{name}: {len(indices)}v, center=({details['center'][0]:.4f},{details['center'][1]:.4f},{details['center'][2]:.4f}), target distance={details['distance']:.6f}m; inspect then accept"
            self.report({'INFO'},scene.modseam_manual_report);return {'FINISHED'}
        except Exception as exc:self.report({'ERROR'},str(exc));return {'CANCELLED'}


class MODSEAM_OT_accept_auto_seam(bpy.types.Operator):
    bl_idname='modseam.accept_auto_seam';bl_label='Accept Candidate as Formal Group';bl_options={'REGISTER','UNDO'}
    def execute(self,context):
        scene=context.scene;obj=scene.modseam_manual_object or context.active_object;role=scene.modseam_manual_role
        if not obj or obj.type!='MESH':self.report({'ERROR'},'Assign a seam mesh');return {'CANCELLED'}
        try:
            indices=group_vertex_indices(obj,role+'_自动候选')
            if not indices:raise RuntimeError(f"Missing {role}_自动候选")
            group=obj.vertex_groups.get(role) or obj.vertex_groups.new(name=role);group.remove(range(len(obj.data.vertices)));group.add(list(indices),1.0,'REPLACE');order=ordered_group_cycle(obj,role)
            scene.modseam_manual_report=f"Accepted {role}: {len(order)}v closed formal seam"
            self.report({'INFO'},scene.modseam_manual_report);return {'FINISHED'}
        except Exception as exc:self.report({'ERROR'},str(exc));return {'CANCELLED'}


class MODSEAM_OT_assign_manual_seam(bpy.types.Operator):
    bl_idname="modseam.assign_manual_seam";bl_label="Selected Edges → Manual Seam";bl_options={'REGISTER','UNDO'}
    def execute(self,context):
        obj=context.active_object;role=context.scene.modseam_manual_role
        if not obj or obj.type!='MESH' or obj.mode!='EDIT':self.report({'ERROR'},"Select one closed edge loop in Edit Mode");return {'CANCELLED'}
        try:
            bm=bmesh.from_edit_mesh(obj.data);order=ordered_selected_boundary(bm);indices=[v.index for v in order];bpy.ops.object.mode_set(mode='OBJECT')
            group=obj.vertex_groups.get(role) or obj.vertex_groups.new(name=role);group.remove(list(range(len(obj.data.vertices))));group.add(indices,1.0,'REPLACE')
            role_attr=ensure_int_attribute(obj.data,'modseam_role');order_attr=ensure_int_attribute(obj.data,'modseam_order');role_id=SEAM_ROLE_IDS[role]
            for item in role_attr.data:
                if item.value==role_id:item.value=0
            for index,vertex_index in enumerate(indices):role_attr.data[vertex_index].value=role_id;order_attr.data[vertex_index].value=index
            bpy.ops.object.mode_set(mode='EDIT');context.scene.modseam_report=f"{role}: tracked {len(order)} vertices/edges with stable order 0..{len(order)-1}"
            self.report({'INFO'},context.scene.modseam_report);return {'FINISHED'}
        except Exception as exc:
            if obj and obj.mode!='EDIT':bpy.ops.object.mode_set(mode='EDIT')
            self.report({'ERROR'},str(exc));return {'CANCELLED'}


class MODSEAM_OT_select_manual_seam(bpy.types.Operator):
    bl_idname="modseam.select_manual_seam";bl_label="Select Tracked Seam";bl_options={'REGISTER','UNDO'}
    def execute(self,context):
        obj=context.scene.modseam_manual_object or context.active_object;role=context.scene.modseam_manual_role
        if not obj or obj.type!='MESH':self.report({'ERROR'},"Assign a manual seam mesh");return {'CANCELLED'}
        indices=group_vertex_indices(obj,role)
        if not indices:self.report({'ERROR'},f"{obj.name} has no {role} group");return {'CANCELLED'}
        if context.active_object!=obj:
            bpy.ops.object.select_all(action='DESELECT');obj.select_set(True);context.view_layer.objects.active=obj
        if obj.mode!='OBJECT':bpy.ops.object.mode_set(mode='OBJECT')
        for v in obj.data.vertices:v.select=v.index in indices
        bpy.ops.object.mode_set(mode='EDIT');bpy.context.tool_settings.mesh_select_mode=(False,True,False)
        context.scene.modseam_report=f"Selected {role}: {len(indices)} vertices";return {'FINISHED'}


class MODSEAM_OT_analyze_manual_seams(bpy.types.Operator):
    bl_idname="modseam.analyze_manual_seams";bl_label="Analyze Manual Seams";bl_options={'REGISTER'}
    def execute(self,context):
        obj=context.scene.modseam_manual_object or context.active_object
        if not obj or obj.type!='MESH':self.report({'ERROR'},"Assign a manual seam mesh");return {'CANCELLED'}
        reports=[];valid=0
        for role,_,_ in SEAM_ROLES:
            if not obj.vertex_groups.get(role):reports.append(f"{role}: missing");continue
            try:
                order=ordered_group_cycle(obj,role);reports.append(f"{role}: {len(order)}v/{len(order)}e closed");valid+=1
            except Exception as exc:reports.append(f"{role}: INVALID ({exc})")
        context.scene.modseam_manual_report=" | ".join(reports);context.scene.modseam_report=f"Manual seam scan: {valid}/{len(SEAM_ROLES)} valid"
        self.report({'INFO'} if valid else {'WARNING'},context.scene.modseam_report);return {'FINISHED'}


class MODSEAM_OT_build_target_strip(bpy.types.Operator):
    bl_idname="modseam.build_target_strip";bl_label="Refine Seam by Longest Edge";bl_options={'REGISTER','UNDO'}
    def execute(self,context):
        obj=context.scene.modseam_manual_object or context.active_object;scene=context.scene;role=scene.modseam_manual_role;target=scene.modseam_manual_target_count
        if not obj or obj.type!='MESH':self.report({'ERROR'},"Assign a manual seam mesh");return {'CANCELLED'}
        if not any(c.name.startswith(WORK_COLLECTION_PREFIX) for c in obj.users_collection):self.report({'ERROR'},"Create/use a MODSEAM_WORK copy; source objects are protected");return {'CANCELLED'}
        if obj.mode!='OBJECT':bpy.ops.object.mode_set(mode='OBJECT')
        try:
            source_group,source,source_kind=resolve_seam_source(obj,role,scene);n=len(source)
            result=refine_seam_group_in_place(obj,source_group,role,target)
            pair_note=''
            pair=interface_pair_for_role(role)
            if obj.vertex_groups.get(pair[0]+'_目标') and obj.vertex_groups.get(pair[1]+'_目标'):
                alignment=align_interface_pair_order(obj,pair[0],pair[1]);pair_note=f"; pair IDs aligned, max={alignment['maximum']:.6f}m"
            scene.modseam_report=f"{role}: {n} → {target}; source={source_kind}; in-place longest-edge cuts={len(result['cuts'])}; no extrusion/no propagation; UV loops interpolated{pair_note}"
            self.report({'INFO'},scene.modseam_report);return {'FINISHED'}
        except Exception as exc:self.report({'ERROR'},str(exc));return {'CANCELLED'}


class MODSEAM_OT_build_paired_targets(bpy.types.Operator):
    bl_idname="modseam.build_paired_targets";bl_label="Refine and Match Pair In Place";bl_options={'REGISTER','UNDO'}
    def execute(self,context):
        scene=context.scene;pair_key=scene.modseam_pair_interface;roles=SEAM_PAIRS[pair_key];count=scene.modseam_manual_target_count
        obj_a=scene.modseam_pair_object_a or scene.modseam_manual_object or context.active_object;obj_b=scene.modseam_pair_object_b or obj_a
        if not obj_a or not obj_b or obj_a.type!='MESH' or obj_b.type!='MESH':self.report({'ERROR'},"Assign Pair Object A and Pair Object B");return {'CANCELLED'}
        for obj in {obj_a,obj_b}:
            if not any(c.name.startswith(WORK_COLLECTION_PREFIX) for c in obj.users_collection):self.report({'ERROR'},f"{obj.name} is not inside a MODSEAM_WORK collection");return {'CANCELLED'}
        try:
            source_a,old_a,kind_a=resolve_seam_source(obj_a,roles[0],scene);source_b,old_b,kind_b=resolve_seam_source(obj_b,roles[1],scene)
            result_a=refine_seam_group_in_place(obj_a,source_a,roles[0],count);result_b=refine_seam_group_in_place(obj_b,source_b,roles[1],count)
            order_a=ordered_group_cycle(obj_a,result_a['target_group']);order_b=ordered_group_cycle(obj_b,result_b['target_group']);points_a=world_positions(obj_a,order_a);points_b=world_positions(obj_b,order_b);mapping=best_ring_mapping(points_a,points_b)
            common=[]
            for i in range(count):
                point=(points_a[i]+points_b[mapping[i]])*.5
                if scene.modseam_force_pair_z:point=force_standard_pair_plane(scene,pair_key,point)
                common.append(point)
            map_a=snap_order_to_targets(obj_a,order_a,common);map_b=snap_order_to_targets(obj_b,order_b,common);write_mapped_order(obj_a,order_a,map_a,roles[0]);write_mapped_order(obj_b,order_b,map_b,roles[1])
            oa=tracked_group_order(obj_a,result_a['target_group']);ob=tracked_group_order(obj_b,result_b['target_group']);pa=world_positions(obj_a,oa);pb=world_positions(obj_b,ob);maximum=max((a-b).length for a,b in zip(pa,pb))
            scene.modseam_report=f"{roles[0]} {result_a['source_count']}→{count} ({kind_a}) + {roles[1]} {result_b['source_count']}→{count} ({kind_b}); in-place/no extrusion; paired max error={maximum:.10f}"
            scene.modseam_pair_report=scene.modseam_report;self.report({'INFO'},scene.modseam_report);return {'FINISHED'}
        except Exception as exc:self.report({'ERROR'},str(exc));return {'CANCELLED'}


class MODSEAM_OT_capture_template(bpy.types.Operator):
    bl_idname='modseam.capture_template';bl_label='Capture Canonical Template';bl_options={'REGISTER','UNDO'}
    def execute(self,context):
        scene=context.scene;obj=scene.modseam_template_object or scene.modseam_manual_object or context.active_object;template_id=scene.modseam_template_id;group_name=scene.modseam_template_source_group
        if not obj or obj.type!='MESH':self.report({'ERROR'},'Assign a template source mesh');return {'CANCELLED'}
        try:
            order=tracked_group_order(obj,group_name);expected=24 if template_id.startswith('Neck') else 72
            if len(order)!=expected:raise RuntimeError(f"{template_id} requires {expected} vertices; {group_name} has {len(order)}")
            world=world_positions(obj,order);coordinates,space,bone=points_to_reference(obj,world,scene.modseam_template_bone)
            data={'schema':'ModularSeamTemplate','schema_version':1,'template_id':template_id,'interface':'Neck' if expected==24 else 'Waist','vertex_count':expected,'coordinate_space':space,'reference_bone':bone,'source_object':obj.name,'source_group':group_name,'positions':[[float(v.x),float(v.y),float(v.z)] for v in coordinates],'ids':[f"{'Neck' if expected==24 else 'Waist'}_{i:02d}" for i in range(expected)]}
            name=template_text_name(template_id);text=bpy.data.texts.get(name) or bpy.data.texts.new(name);text.clear();text.write(json.dumps(data,ensure_ascii=False,indent=2));scene.modseam_template_report=f"Captured {template_id}: {expected} points in {space} space";scene.modseam_report=scene.modseam_template_report;self.report({'INFO'},scene.modseam_template_report);return {'FINISHED'}
        except Exception as exc:self.report({'ERROR'},str(exc));return {'CANCELLED'}


class MODSEAM_OT_apply_template_pair(bpy.types.Operator):
    bl_idname='modseam.apply_template_pair';bl_label='Apply Template to Interface Pair';bl_options={'REGISTER','UNDO'}
    def execute(self,context):
        scene=context.scene;template_id=scene.modseam_template_id
        try:
            data=load_template(template_id);pair='上中' if data['interface']=='Neck' else '中下';roles=SEAM_PAIRS[pair];obj_a=scene.modseam_pair_object_a or scene.modseam_manual_object;obj_b=scene.modseam_pair_object_b or scene.modseam_manual_object
            if not obj_a or not obj_b:raise RuntimeError('Assign Pair Object A and B (they may be the same object)')
            for obj in {obj_a,obj_b}:
                if not any(c.name.startswith(WORK_COLLECTION_PREFIX) for c in obj.users_collection):raise RuntimeError(f"{obj.name} is not inside a MODSEAM_WORK collection")
            source_a,old_a,kind_a=resolve_seam_source(obj_a,roles[0],scene);source_b,old_b,kind_b=resolve_seam_source(obj_b,roles[1],scene);ra=refine_seam_group_in_place(obj_a,source_a,roles[0],data['vertex_count']);rb=refine_seam_group_in_place(obj_b,source_b,roles[1],data['vertex_count'])
            target_a=points_from_reference(obj_a,data['positions'],data['coordinate_space'],data['reference_bone']);target_b=points_from_reference(obj_b,data['positions'],data['coordinate_space'],data['reference_bone']);oa=ordered_group_cycle(obj_a,ra['target_group']);ob=ordered_group_cycle(obj_b,rb['target_group']);map_a=snap_order_to_targets(obj_a,oa,target_a);map_b=snap_order_to_targets(obj_b,ob,target_b);write_mapped_order(obj_a,oa,map_a,roles[0]);write_mapped_order(obj_b,ob,map_b,roles[1])
            oa=tracked_group_order(obj_a,ra['target_group']);ob=tracked_group_order(obj_b,rb['target_group']);pa,_s,_b=points_to_reference(obj_a,world_positions(obj_a,oa),data['reference_bone']);pb,_s,_b=points_to_reference(obj_b,world_positions(obj_b,ob),data['reference_bone']);template=[Vector(v) for v in data['positions']];error=max(max((a-b).length for a,b in zip(pa,template)),max((a-b).length for a,b in zip(pb,template)))
            scene.modseam_template_report=f"Applied {template_id}: {ra['source_count']}→{data['vertex_count']} ({kind_a}) and {rb['source_count']}→{data['vertex_count']} ({kind_b}); in-place/no extrusion; reference error={error:.10f}";scene.modseam_report=scene.modseam_template_report;self.report({'INFO'},scene.modseam_template_report);return {'FINISHED'}
        except Exception as exc:self.report({'ERROR'},str(exc));return {'CANCELLED'}


class MODSEAM_OT_export_template(bpy.types.Operator):
    bl_idname='modseam.export_template';bl_label='Export Template JSON';bl_options={'REGISTER'}
    def execute(self,context):
        scene=context.scene
        try:
            data=load_template(scene.modseam_template_id);path=Path(bpy.path.abspath(scene.modseam_template_export_path));path.parent.mkdir(parents=True,exist_ok=True);path.write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf8');scene.modseam_template_report=f"Exported {data['template_id']} to {path}";self.report({'INFO'},scene.modseam_template_report);return {'FINISHED'}
        except Exception as exc:self.report({'ERROR'},str(exc));return {'CANCELLED'}


class MODSEAM_PT_panel(bpy.types.Panel):
    bl_label = "Modular Seam"
    bl_idname = "MODSEAM_PT_panel"
    bl_space_type = 'VIEW_3D'
    bl_region_type = 'UI'
    bl_category = "Modular Seam"

    def draw(self, context):
        layout = self.layout
        safe=layout.box();safe.label(text="Safe Component Workflow",icon='FILE_BACKUP')
        safe.operator("modseam.make_work_copy",icon='DUPLICATE')
        safe.prop(context.scene,"modseam_scan_object")
        safe.operator("modseam.scan_components",icon='VIEWZOOM')
        if context.scene.modseam_component_report:safe.label(text=context.scene.modseam_component_report)
        safe.prop(context.scene,"modseam_candidate_cut_z")
        safe.operator("modseam.preview_cut_risk",icon='MOD_BOOLEAN')
        if context.scene.modseam_cut_report:safe.label(text=context.scene.modseam_cut_report)
        safe.separator();safe.label(text="Legacy Optional Extension (not standard seam)",icon='MOD_SKIN')
        safe.prop(context.scene,"modseam_extend_target_z")
        safe.prop(context.scene,"modseam_extend_rings")
        safe.prop(context.scene,"modseam_extend_scale")
        safe.prop(context.scene,"modseam_target_shape_blend")
        safe.prop(context.scene,"modseam_uv_extend_step")
        safe.operator("modseam.extend_boundary",icon='MESH_GRID')
        safe.operator("modseam.clear_preview",icon='X')
        manual=layout.box();manual.label(text="12-Role Manual-First Seam Source",icon='GROUP_VERTEX')
        manual.prop(context.scene,"modseam_seam_source_mode")
        manual.prop(context.scene,"modseam_manual_object")
        manual.prop(context.scene,"modseam_manual_role")
        manual.prop(context.scene,"modseam_wrist_x")
        manual.prop(context.scene,"modseam_ankle_z")
        if context.scene.modseam_seam_source_mode!='MANUAL':
            manual.operator("modseam.find_auto_seam",icon='VIEWZOOM')
            manual.operator("modseam.accept_auto_seam",icon='CHECKMARK')
        if context.scene.modseam_seam_source_mode!='AUTO':manual.operator("modseam.assign_manual_seam",icon='PLUS')
        manual.operator("modseam.select_manual_seam",icon='RESTRICT_SELECT_OFF')
        manual.operator("modseam.analyze_manual_seams",icon='VIEWZOOM')
        if context.scene.modseam_manual_report:manual.label(text=context.scene.modseam_manual_report)
        manual.separator();manual.label(text="Target Count Transition (WORK only)")
        manual.prop(context.scene,"modseam_manual_target_count")
        manual.prop(context.scene,"modseam_target_strip_z")
        manual.prop(context.scene,"modseam_target_strip_scale")
        manual.operator("modseam.build_target_strip",icon='MOD_TRIANGULATE')
        manual.separator();manual.label(text="Unity-Ready Paired Template",icon='LINKED')
        manual.prop(context.scene,"modseam_pair_interface")
        manual.prop(context.scene,"modseam_pair_object_a")
        manual.prop(context.scene,"modseam_pair_object_b")
        manual.prop(context.scene,"modseam_force_pair_z")
        manual.operator("modseam.build_paired_targets",icon='AUTOMERGE_ON')
        if context.scene.modseam_pair_report:manual.label(text=context.scene.modseam_pair_report)
        template=layout.box();template.label(text="Canonical Interface Template",icon='OUTLINER_DATA_MESH')
        template.prop(context.scene,"modseam_template_id")
        template.prop(context.scene,"modseam_template_object")
        template.prop(context.scene,"modseam_template_source_group")
        template.prop(context.scene,"modseam_template_bone")
        template.operator("modseam.capture_template",icon='IMPORT')
        template.separator();template.prop(context.scene,"modseam_pair_object_a");template.prop(context.scene,"modseam_pair_object_b")
        template.operator("modseam.apply_template_pair",icon='MOD_DATA_TRANSFER')
        template.prop(context.scene,"modseam_template_export_path")
        template.operator("modseam.export_template",icon='EXPORT')
        if context.scene.modseam_template_report:template.label(text=context.scene.modseam_template_report)
        layout.separator()
        box = layout.box()
        box.label(text="Three-Part Character", icon='ARMATURE_DATA')
        box.prop(context.scene, "modseam_head")
        box.prop(context.scene, "modseam_upper")
        box.prop(context.scene, "modseam_lower")
        box.separator()
        box.label(text="Visual Inspection", icon='HIDE_OFF')
        box.prop(context.scene, "modseam_neck_z")
        box.prop(context.scene, "modseam_waist_z")
        box.prop(context.scene, "modseam_preview_band")
        box.operator("modseam.preview_state", icon='SHADING_WIRE')
        box.operator("modseam.clear_preview", icon='X')
        box.separator()
        box.operator("modseam.analyze_three", icon='VIEWZOOM')
        box.operator("modseam.repair_three", icon='MOD_DATA_TRANSFER')
        box.operator("modseam.validate_three", icon='CHECKMARK')
        if context.scene.modseam_top_report:
            box.label(text=context.scene.modseam_top_report)
        if context.scene.modseam_bottom_report:
            box.label(text=context.scene.modseam_bottom_report)
        layout.separator()
        layout.label(text="Single Seam Utilities", icon='MESH_DATA')
        layout.label(text="Active: body/target")
        layout.label(text="Other: clothing/source")
        layout.operator("modseam.analyze")
        layout.operator("modseam.snap")
        layout.operator("modseam.copy_weights")
        layout.prop(context.scene, "modseam_tolerance")
        layout.operator("modseam.validate")
        layout.separator()
        layout.label(text=context.scene.modseam_report or "No report yet", icon='INFO')


classes = (MODSEAM_OT_analyze, MODSEAM_OT_snap, MODSEAM_OT_weights, MODSEAM_OT_validate,
           MODSEAM_OT_analyze_three, MODSEAM_OT_repair_three, MODSEAM_OT_validate_three,
           MODSEAM_OT_preview_state, MODSEAM_OT_clear_preview, MODSEAM_OT_make_work_copy,
           MODSEAM_OT_scan_components, MODSEAM_OT_preview_cut_risk, MODSEAM_OT_extend_boundary,
           MODSEAM_OT_find_auto_seam, MODSEAM_OT_accept_auto_seam,
           MODSEAM_OT_assign_manual_seam, MODSEAM_OT_select_manual_seam, MODSEAM_OT_analyze_manual_seams,
           MODSEAM_OT_build_target_strip, MODSEAM_OT_build_paired_targets,
           MODSEAM_OT_capture_template, MODSEAM_OT_apply_template_pair, MODSEAM_OT_export_template,
           MODSEAM_PT_panel)


def register():
    for cls in classes:
        bpy.utils.register_class(cls)
    bpy.types.Scene.modseam_tolerance = bpy.props.FloatProperty(name="Tolerance", default=0.0001, min=0.0000001, unit='LENGTH')
    bpy.types.Scene.modseam_report = bpy.props.StringProperty(name="Report", default="")
    bpy.types.Scene.modseam_top_report = bpy.props.StringProperty(name="Head/Upper Report", default="")
    bpy.types.Scene.modseam_bottom_report = bpy.props.StringProperty(name="Upper/Lower Report", default="")
    bpy.types.Scene.modseam_head = bpy.props.PointerProperty(name="Head / Top", type=bpy.types.Object, poll=lambda self, obj: obj.type == 'MESH')
    bpy.types.Scene.modseam_upper = bpy.props.PointerProperty(name="Upper Body / Middle", type=bpy.types.Object, poll=lambda self, obj: obj.type == 'MESH')
    bpy.types.Scene.modseam_lower = bpy.props.PointerProperty(name="Lower Body / Bottom", type=bpy.types.Object, poll=lambda self, obj: obj.type == 'MESH')
    bpy.types.Scene.modseam_neck_z = bpy.props.FloatProperty(name="Neck Cut Z", default=0.8314985, unit='LENGTH')
    bpy.types.Scene.modseam_waist_z = bpy.props.FloatProperty(name="Waist Cut Z", default=0.4945343, unit='LENGTH')
    bpy.types.Scene.modseam_preview_band = bpy.props.FloatProperty(name="Preview Band", default=0.08, min=0.001, unit='LENGTH')
    bpy.types.Scene.modseam_scan_object = bpy.props.PointerProperty(name="Scan Mesh",type=bpy.types.Object,poll=lambda self,obj:obj.type=='MESH')
    bpy.types.Scene.modseam_candidate_cut_z = bpy.props.FloatProperty(name="Candidate Cut Z",default=0.514,unit='LENGTH')
    bpy.types.Scene.modseam_component_count = bpy.props.IntProperty(name="Component Count",default=0)
    bpy.types.Scene.modseam_component_report = bpy.props.StringProperty(name="Component Report",default="")
    bpy.types.Scene.modseam_cut_report = bpy.props.StringProperty(name="Cut Report",default="")
    bpy.types.Scene.modseam_extend_target_z = bpy.props.FloatProperty(name="Extension Target Z",default=0.514,unit='LENGTH')
    bpy.types.Scene.modseam_extend_rings = bpy.props.IntProperty(name="New Quad Rings",default=3,min=1,max=12)
    bpy.types.Scene.modseam_extend_scale = bpy.props.FloatProperty(name="Final XY Scale",default=1.0,min=0.5,max=1.5)
    bpy.types.Scene.modseam_uv_extend_step = bpy.props.FloatProperty(name="New UV Step",default=0.01,min=0.00001,max=1.0)
    bpy.types.Scene.modseam_target_shape_blend = bpy.props.FloatProperty(name="Target Shape Blend",default=0.65,min=0.0,max=1.0,description="Smooth only new rings toward an ellipse; original mesh stays unchanged")
    bpy.types.Scene.modseam_seam_source_mode = bpy.props.EnumProperty(name="Interface Source",items=(('MANUAL','Manual Groups','Use only manually selected formal seam groups'),('MANUAL_FIRST','Manual First + Auto Fallback','Use a valid formal group first; create a separate automatic candidate only when the group is missing'),('AUTO','Automatic Candidate','Ignore the formal group and use a separate automatic candidate')),default='MANUAL_FIRST')
    bpy.types.Scene.modseam_manual_object = bpy.props.PointerProperty(name="Manual Seam Mesh",type=bpy.types.Object,poll=lambda self,obj:obj.type=='MESH')
    bpy.types.Scene.modseam_manual_role = bpy.props.EnumProperty(name="Seam Role",items=SEAM_ROLES,default="中下_中")
    bpy.types.Scene.modseam_wrist_x = bpy.props.FloatProperty(name="Wrist Plane |X|",default=0.34,min=0.0,unit='LENGTH')
    bpy.types.Scene.modseam_ankle_z = bpy.props.FloatProperty(name="Ankle Plane Z",default=0.11,unit='LENGTH')
    bpy.types.Scene.modseam_manual_target_count = bpy.props.IntProperty(name="Target Vertices",default=72,min=3,max=512)
    bpy.types.Scene.modseam_target_strip_z = bpy.props.FloatProperty(name="Target Ring Z",default=0.514,unit='LENGTH')
    bpy.types.Scene.modseam_target_strip_scale = bpy.props.FloatProperty(name="Target Ring Scale",default=1.0,min=0.5,max=1.5)
    bpy.types.Scene.modseam_manual_report = bpy.props.StringProperty(name="Manual Seam Report",default="")
    bpy.types.Scene.modseam_pair_interface = bpy.props.EnumProperty(name="Interface Pair",items=(("上中","颈部：头部与上衣",""),("中下","腰部：上衣与裤子",""),("手左","左手腕：上衣与手套",""),("手右","右手腕：上衣与手套",""),("脚踝左","左脚踝：裤子与鞋",""),("脚踝右","右脚踝：裤子与鞋","")),default="手左")
    bpy.types.Scene.modseam_force_pair_z = bpy.props.BoolProperty(name="Force Standard Interface Plane",default=True)
    bpy.types.Scene.modseam_pair_target_z = bpy.props.FloatProperty(name="Common Target Z",default=0.49171,unit='LENGTH')
    bpy.types.Scene.modseam_pair_report = bpy.props.StringProperty(name="Pair Report",default="")
    bpy.types.Scene.modseam_template_id = bpy.props.EnumProperty(name="Template",items=(("Neck24_v1","Neck24_v1",""),("Waist72_v1","Waist72_v1","")),default="Waist72_v1")
    bpy.types.Scene.modseam_template_object = bpy.props.PointerProperty(name="Template Source Mesh",type=bpy.types.Object,poll=lambda self,obj:obj.type=='MESH')
    bpy.types.Scene.modseam_template_source_group = bpy.props.StringProperty(name="Source Group",default="中下_中_目标")
    bpy.types.Scene.modseam_template_bone = bpy.props.StringProperty(name="Reference Bone",default="mixamorig:Hips")
    bpy.types.Scene.modseam_pair_object_a = bpy.props.PointerProperty(name="Pair Object A",type=bpy.types.Object,poll=lambda self,obj:obj.type=='MESH')
    bpy.types.Scene.modseam_pair_object_b = bpy.props.PointerProperty(name="Pair Object B",type=bpy.types.Object,poll=lambda self,obj:obj.type=='MESH')
    bpy.types.Scene.modseam_template_export_path = bpy.props.StringProperty(name="Template JSON",default="//Waist72_v1.json",subtype='FILE_PATH')
    bpy.types.Scene.modseam_template_report = bpy.props.StringProperty(name="Template Report",default="")


def unregister():
    for name in ("modseam_template_report","modseam_template_export_path","modseam_pair_object_b","modseam_pair_object_a","modseam_template_bone","modseam_template_source_group","modseam_template_object","modseam_template_id","modseam_pair_report","modseam_pair_target_z","modseam_force_pair_z","modseam_pair_interface","modseam_manual_report","modseam_target_strip_scale","modseam_target_strip_z","modseam_manual_target_count","modseam_ankle_z","modseam_wrist_x","modseam_manual_role","modseam_manual_object","modseam_seam_source_mode","modseam_target_shape_blend","modseam_uv_extend_step","modseam_extend_scale","modseam_extend_rings","modseam_extend_target_z","modseam_cut_report","modseam_component_report","modseam_component_count","modseam_candidate_cut_z","modseam_scan_object","modseam_preview_band", "modseam_waist_z", "modseam_neck_z", "modseam_lower", "modseam_upper", "modseam_head", "modseam_bottom_report", "modseam_top_report", "modseam_report", "modseam_tolerance"):
        if hasattr(bpy.types.Scene,name):delattr(bpy.types.Scene,name)
    for cls in reversed(classes):
        bpy.utils.unregister_class(cls)


if __name__ == "__main__":
    register()
