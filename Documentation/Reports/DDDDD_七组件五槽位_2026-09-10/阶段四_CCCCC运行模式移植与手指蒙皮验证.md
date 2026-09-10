# 阶段四：CCCCC 运行模式移植与手指蒙皮验证

日期：`2026-09-10（Asia/Shanghai）`

## 目标

在不修改旧 CCCCC 场景和算法的前提下，把其 Play Mode 解耦方式移植到 DDDDD 测试场景，同时继续使用 DDDDD 接缝协议、七组件资源与 `DDDDDSevenPartAssembler`。

## 冲突处理

旧 CCCCC 组装器不能直接读取当前 DDDDD 手腕：

- CCCCC 左右手腕为 Wrist40；
- DDDDD 左右手腕为 Wrist64；
- CCCCC 可以通过 `alreadyCanonicalHumanRig` 跳过完整 BindPose 转换；
- DDDDD 两套 FBX 必须执行来源 BindPose 到主体 BindPose 的转换。

因此没有让 DDDDD 资源调用 `FiveSlotRuntimeAssembler`。本阶段只复刻 CCCCC 的 UI、预览、处理器和正式角色替换结构，底层继续调用 DDDDD 安全核心。

## 新运行结构

```text
C 键打开 DDDDDSevenPartWardrobeUI
→ 五个逻辑槽位改变待选组合
→ DDDDDSevenPartTPosePreview 请求同算法预览
→ DDDDDSevenPartWardrobeProcessor 分帧构建并缓存
→ DDDDDSevenPartAssembler 执行 BindPose、六接缝和七网格合并
→ 点击应用后替换 PlayerRoot/CharacterVisual
```

新增运行时组件：

- `DDDDDSevenPartWardrobeProcessor.cs`；
- `DDDDDSevenPartWardrobeUI.cs`；
- `DDDDDSevenPartTPosePreview.cs`；
- `DDDDDSevenPartFootGroundMonitor.cs`。

## 场景

已重建：

```text
Assets/DDDDD/Scenes/DDDDD_七组件五槽位换装测试.unity
```

主要节点：

```text
七物理部件换装实验系统_DDDDD
SevenSlotPreviewRoot
PlayerRoot_DDDDD_SevenPart
└─ CharacterVisual
Main Camera
WardrobeTestGround_禁止删除
Directional Light_Key
Directional Light_Fill
```

系统根节点挂载独立 Processor、Preview、UI 和脚底监视器。正式生成角色只进入 `CharacterVisual`；预览角色只进入 `SevenSlotPreviewRoot`，关闭面板后销毁预览。

## 自动验证

测试环境：Unity 2022.3.62f3c1 隔离项目副本。

结果：

- 四个 Unity C# 工程编译：0 警告、0 错误；
- Play Mode 自动应用五槽位全部 32 种组合：`32/32 PASS`；
- 每个结果：1 个最终 `SkinnedMeshRenderer`、7 个 SubMesh、65 Bone、65 BindPose；
- 每个组合的最终网格均检测到左手 15 根、右手 15 根实际参与蒙皮的手指骨；
- 第一套手套组合的手指权重点：左 2068、右 1717；
- 第二套手套组合的手指权重点：左 1572、右 1438；
- 没有触发接缝 0.12 m 保护阈值或运行时异常。

机器报告：

```text
Assets/DDDDD/Validation/2026-09-10_DDDDD_CCCCC模式_32组合测试.tsv
```

## 人工测试方法

1. 打开 DDDDD 测试场景。
2. 进入 Play Mode，等待初始 `11111` 构建完成。
3. 按 `C` 打开面板。
4. 点击五个槽位的“初始/久经沙场”按钮。
5. 确认右侧 T-Pose 预览随选择刷新。
6. 点击“应用到当前场景角色”。
7. 使用 WASD、Shift、Space 测试移动、奔跑和跳跃。
8. 使用 Q/E 调整相机距离，检查手指、手腕、脚踝和脚底。
9. 再按 C 关闭面板，确认预览对象被清除，正式角色保持不变。

## 影响范围

- 修改范围：`Assets/DDDDD` 和仓库对应文档；
- CCCCC 原场景与源码：未修改；
- Unity2：未修改；
- Blender 文件与 FBX：未修改；
- DDDDD 接缝协议和核心算法：未降级或替换。
