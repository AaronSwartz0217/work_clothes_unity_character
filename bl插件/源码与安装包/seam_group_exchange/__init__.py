bl_info = {
    "name": "Seam Group Exchange",
    "author": "Codex",
    "version": (1, 0, 0),
    "blender": (3, 6, 0),
    "location": "View3D > Sidebar > Seam Exchange",
    "description": "Bake named seam vertex groups to UV2 and export a Unity-readable manifest",
    "category": "Import-Export",
}

import bpy
import json
from pathlib import Path
from mathutils import Vector

ROLES = (("上中_上", 1), ("上中_中", 2), ("中下_中", 3), ("中下_下", 4))


def group_indices(obj, name):
    group = obj.vertex_groups.get(name)
    if group is None:
        return []
    return [v.index for v in obj.data.vertices if any(x.group == group.index and x.weight > .5 for x in v.groups)]


def ordered_indices(obj, name):
    indices = group_indices(obj, name)
    attribute = obj.data.attributes.get("modseam_order")
    if attribute and attribute.domain == "POINT":
        values = [(attribute.data[i].value, i) for i in indices]
        if len({value for value, _ in values}) == len(values):
            return [i for _, i in sorted(values)], "modseam_order"
    allowed = set(indices); adjacency = {i: [] for i in indices}
    for edge in obj.data.edges:
        a, b = edge.vertices
        if a in allowed and b in allowed:
            adjacency[a].append(b); adjacency[b].append(a)
    if indices and all(len(adjacency[i]) == 2 for i in indices):
        start = max(indices, key=lambda i: (obj.data.vertices[i].co.x, -obj.data.vertices[i].co.y, obj.data.vertices[i].co.z))
        result = [start]; previous = None; current = start
        while len(result) < len(indices):
            choices = [v for v in adjacency[current] if v != previous]
            next_value = choices[0] if choices[0] not in result else (choices[1] if len(choices) > 1 else choices[0])
            previous, current = current, next_value
            if current == start: break
            result.append(current)
        if len(result) == len(indices): return result, "edge_cycle"
    center = sum((obj.data.vertices[i].co for i in indices), Vector()) / max(1, len(indices))
    return sorted(indices, key=lambda i: __import__('math').atan2(obj.data.vertices[i].co.y-center.y, obj.data.vertices[i].co.x-center.x)), "angular_fallback"


def armature_and_bone(obj, bone_name):
    armature = obj.parent if obj.parent and obj.parent.type == 'ARMATURE' else None
    if armature is None:
        armature = next((m.object for m in obj.modifiers if m.type == 'ARMATURE' and m.object), None)
    bone = armature.data.bones.get(bone_name) if armature else None
    return armature, bone


def to_bone_space(obj, point, bone_name):
    armature, bone = armature_and_bone(obj, bone_name)
    world = obj.matrix_world @ point
    if armature and bone:
        return bone.matrix_local.inverted() @ armature.matrix_world.inverted() @ world
    return point.copy()


class SEAMX_OT_export(bpy.types.Operator):
    bl_idname = "seamx.export"
    bl_label = "Bake UV2 + Export Manifest"
    bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        obj = context.scene.seamx_object or context.active_object
        if not obj or obj.type != 'MESH': self.report({'ERROR'}, "Select a skinned mesh"); return {'CANCELLED'}
        try:
            mesh = obj.data; layer = mesh.uv_layers.get("MODSEAM_ID") or mesh.uv_layers.new(name="MODSEAM_ID")
            for value in layer.data: value.uv = (0, 0)
            groups = []
            for base_name, role in ROLES:
                if role in (1, 2) and not context.scene.seamx_include_neck: continue
                if role in (3, 4) and not context.scene.seamx_include_waist: continue
                name = base_name + "_目标" if obj.vertex_groups.get(base_name + "_目标") else base_name
                if not obj.vertex_groups.get(name): continue
                order, method = ordered_indices(obj, name)
                if not order: continue
                vertex_order = {vertex: index + 1 for index, vertex in enumerate(order)}
                for loop in mesh.loops:
                    if loop.vertex_index in vertex_order: layer.data[loop.index].uv = (float(role), float(vertex_order[loop.vertex_index]))
                groups.append({
                    "name": name, "base_name": base_name, "role": role, "count": len(order), "order_method": method,
                    "points": [{
                        "id": index + 1, "vertex_index_blender": vertex,
                        "object_local": list(mesh.vertices[vertex].co),
                        "reference_bone_local": list(to_bone_space(obj, mesh.vertices[vertex].co, context.scene.seamx_reference_bone)),
                    } for index, vertex in enumerate(order)]
                })
            if not groups: raise RuntimeError("No supported seam groups found")
            data = {"schema":"SeamGroupManifest","schema_version":1,"object":obj.name,"mesh":mesh.name,
                    "reference_bone":context.scene.seamx_reference_bone,"uv_channel":"MODSEAM_ID","groups":groups}
            path = Path(bpy.path.abspath(context.scene.seamx_export_path)); path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
            context.scene.seamx_report = ", ".join(f"{g['name']}={g['count']}" for g in groups)
            self.report({'INFO'}, f"Exported {path.name}: {context.scene.seamx_report}"); return {'FINISHED'}
        except Exception as exc: self.report({'ERROR'}, str(exc)); return {'CANCELLED'}


class SEAMX_PT_panel(bpy.types.Panel):
    bl_label = "Seam Group Exchange"; bl_idname = "SEAMX_PT_panel"; bl_space_type = 'VIEW_3D'; bl_region_type = 'UI'; bl_category = "Seam Exchange"
    def draw(self, context):
        layout=self.layout;layout.prop(context.scene,"seamx_object");layout.prop(context.scene,"seamx_include_neck");layout.prop(context.scene,"seamx_include_waist");layout.prop(context.scene,"seamx_reference_bone");layout.prop(context.scene,"seamx_export_path");layout.operator("seamx.export",icon='EXPORT')
        if context.scene.seamx_report:layout.label(text=context.scene.seamx_report)


CLASSES=(SEAMX_OT_export,SEAMX_PT_panel)
def register():
    for cls in CLASSES:bpy.utils.register_class(cls)
    bpy.types.Scene.seamx_object=bpy.props.PointerProperty(name="Mesh",type=bpy.types.Object,poll=lambda self,obj:obj.type=='MESH')
    bpy.types.Scene.seamx_reference_bone=bpy.props.StringProperty(name="Reference Bone",default="mixamorig:Hips")
    bpy.types.Scene.seamx_include_neck=bpy.props.BoolProperty(
        name="Include Neck Interface",
        description="Export Neck24 seam data by default; disable only for waist-only assets",
        default=True,
    )
    bpy.types.Scene.seamx_include_waist=bpy.props.BoolProperty(name="Include Waist Interface",default=True)
    bpy.types.Scene.seamx_export_path=bpy.props.StringProperty(name="Manifest",default="//character.seamgroups",subtype='FILE_PATH')
    bpy.types.Scene.seamx_report=bpy.props.StringProperty(default="")
def unregister():
    for name in ("seamx_report","seamx_export_path","seamx_reference_bone","seamx_include_waist","seamx_include_neck","seamx_object"):
        if hasattr(bpy.types.Scene,name):delattr(bpy.types.Scene,name)
    for cls in reversed(CLASSES):bpy.utils.unregister_class(cls)
if __name__=="__main__":register()
