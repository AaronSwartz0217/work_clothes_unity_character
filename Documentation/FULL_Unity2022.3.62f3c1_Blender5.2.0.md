# FULL — Unity 2022.3.62f3c1 / Blender 5.2.0 LTS

日期：2026-09-17

分支：`codex/FULL-unity2022.3.62f3c1-blender5.2.0`

## 固定环境

- Unity：`2022.3.62f3c1`
- Blender：`5.2.0 LTS`
- Blender 插件：`Seam Cut & Count Only 2.1.0`
- Unity 换装资源根目录：`Assets/DDDDD`

## Blender 5.2 迁移范围

1. 接缝插件继续遵守“只补点、切割、分件，不移动原顶点”的生产约束。
2. 插件最低版本调整为 Blender 5.2.0。
3. 增加 Blender Extension 清单，可通过 `Install from Disk` 安装。
4. FBX 回环验证改用 Blender 5.2 原生 C++/ufbx 导入器：`bpy.ops.wm.fbx_import`。
5. FBX 导出继续使用 Blender 官方 `bpy.ops.export_scene.fbx`，维持当前已通过 Unity 验证的导出参数。
6. 当前 DDDDD 七部件 FBX 本身不携带材质记录；Blender 3.6 旧导入器与 Blender 5.2 ufbx 的结果一致。材质继续由 Unity Outfit Set 指定，因此验证器将其记录为警告而不是几何协议失败。

## 不在本次迁移中改变的内容

- 不改变男女接缝点数标准。
- 不改变 `MODSEAM_ID` 的 UV2 Role/ID 协议。
- 不改变 Unity DDDDD 七物理部件、五个 UI 槽位的装配协议。
- 不重新生成或覆盖 CCCCC 模型。
- 不将 Blender 的导入器变化当作接缝位置或蒙皮问题的自动修复。

## 唯一正式场景

DDDDD 只保留：

`Assets/DDDDD/Scenes/DDDDD_七组件五槽位换装测试.unity`

旧五对象场景、旧场景生成器和 `DDDDDFiveObjectWardrobeDemo` 已从该版本分支移除。

## 验证要求

正式资源必须依次通过：

1. Blender 5.2 插件注册、内部闭环补点测试；
2. 七部件 FBX 使用 ufbx 重新导入；
3. 网格、骨架、对象缩放、UV2、权重及材质检查；
4. Unity 2022.3.62f3c1 编译和 DDDDD 场景运行测试。

在全部验证完成前，原 `FULL` 分支仍作为 Blender 3.6 工作流的可回退基线。
