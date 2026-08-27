# Mixamo 单骨架模块化换装系统 v1.0

## 最终运行结构

```text
Player
├─ Animator（唯一）
├─ mixamorig:Hips（唯一 Mixamo 骨架）
├─ BodyRegions
└─ Equipment
   ├─ Head_xxx（只有 SkinnedMeshRenderer）
   ├─ Top_xxx
   ├─ Pants_xxx
   ├─ Shoes_xxx
   └─ Gloves_xxx
```

服装 FBX 可以携带一套临时 Mixamo 骨架，以保存权重和 Bind Pose。装备时系统只复制服装的
`SkinnedMeshRenderer`，按规范化后的 Mixamo 骨骼名映射到玩家主骨架，之后销毁整个临时 FBX
实例。因此游戏场景最终只有一套骨架和一个 Animator。

## ID 与槽位

| ID 区域 | 槽位 | 合并规则 |
|---|---|---|
| 头部装备 | `Head` | 帽子、头盔、面罩；默认不替换脸 |
| 上衣 | `Top` | 左右袖及上衣配饰属于同一件 |
| 裤子 | `Pants` | 左右裤腿、腰包、腿包和护膝属于同一件 |
| 鞋 | `Shoes` | 左右鞋一起替换 |
| 手套 | `Gloves` | 左右手套一起替换 |

ID 颜色只用于设计和拆分，不进入最终游戏材质。

## 美术资产硬性规范

1. 全部服装使用角色同一份 Mixamo Rest Pose 蒙皮，禁止移动、缩放或重命名骨骼。
2. 推荐骨骼前缀 `mixamorig:`；系统也兼容无前缀和 `mixamorig_`。
3. Blender 导出 FBX 前，对服装网格应用 Rotation/Scale，骨架不要 Apply Pose as Rest Pose。
   服装 SkinnedMeshRenderer 节点的局部位置/旋转必须归零，缩放必须为 1。
4. 服装至少保留实际用到的骨骼；建议每顶点最多 4 个权重。
5. 不同版型使用独立 `WardrobeItem`；同模型异色使用 `Material Variants`。
6. 带 BlendShape 的衣服会复制当前权重，但 BlendShape 名称仍应遵循角色项目规范。

## Unity 配置

1. 将本目录复制进项目 `Assets`。
2. 给玩家根节点添加 `WardrobeController`。
3. `Skeleton Root` 指向包含 Mixamo Hips 的骨架根；场景里只保留该骨架的 Animator。
4. 将身体按需要拆为可隐藏 Renderer，并配置 `BodyRegionRenderer`。
5. 创建 `WardrobeItem` 和 `WardrobeCatalog` 资产。
6. 用 `Tools > Wasteland Wardrobe > Validate Selected Mixamo Clothing` 检查服装。
7. 调用 `Equip(item, variant)`、`Unequip(slot)` 完成换装。

## 换装工作台

在 Unity 菜单打开 `Tools > Wasteland Wardrobe > 换装工作台`。

- 可直接拖入带 Mixamo Hips 的 FBX 或角色 Prefab进行观看，工具会自动建立临时预览控制器。
- 普通换装的每个槽位可直接拖入已蒙皮、已配置材质的服装 Prefab，无需预先创建 WardrobeItem；正式项目仍建议使用 WardrobeItem/Catalog。
- 左侧配置 Head、Top、Pants、Shoes、Gloves 五个槽位及材质变体。
- 右侧左键旋转、滚轮缩放、右键调整高度，也可启用自动旋转。
- `应用到场景角色` 会把当前搭配应用到指定的场景 `WardrobeController`。
- 预览中的服装临时骨架会在绑定后销毁，始终使用预览角色唯一的 Mixamo 骨架。
- 普通换装与嵌合模式集中在同一菜单入口，通过顶部页签切换。
- 预览会读取实际 Renderer Bounds 自动居中、缩放并转到正面，也可点击“正面适配”重新构图。
- 嵌合部件不再通过骨骼范围猜测，只按对象名结尾识别：`上`=头部、`中`=上身、`下`=下身。
- 未带 `上/中/下` 后缀的 Renderer 不会被自动拆除，并会计入未识别数量。

## 已实现

- 单一 Mixamo 骨架运行结构
- `mixamorig:` 前缀兼容与不区分大小写映射
- 新服装验证成功后才卸下旧服装
- Bind Pose 数量与骨骼数量强制校验
- 临时服装骨架自动销毁
- Head/Top/Pants/Shoes/Gloves 槽位互斥
- 身体区域组合遮挡
- 同版型材质变体
- JSON 存档与目录恢复
- FBX/Prefab 基础验证菜单

## 素材到位后仍需验证

- 主角色与服装 Bind Pose 是否真正一致
- 腋下、腰胯、膝盖、手腕和脚踝极限动作
- 身体遮挡区域拆分
- LOD、Addressables、网络同步和装备属性系统
