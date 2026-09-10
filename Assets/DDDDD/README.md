# DDDDD 七物理组件 / 五逻辑槽位换装测试

当前 DDDDD 场景只使用最新七组件资源：

```text
H 头部
T 上衣
GL 左手套
GR 右手套
P 裤子
SL 左鞋
SR 右鞋
```

界面仍按五个逻辑槽位操作：`头部—上衣—手套—裤子—鞋子`。选择手套或鞋子时，左右部件会成对切换。

## 测试场景

```text
Assets/DDDDD/Scenes/DDDDD_七组件五槽位换装测试.unity
```

进入 Play Mode 后：

- `C`：打开/关闭换装面板。
- 在面板中分别选择头部、上衣、手套、裤子和鞋子；手套、鞋子自动成对切换左右部件。
- 每次改变选择都会通过正式 DDDDD 算法刷新右侧 T-Pose 预览。
- 点击“应用到当前场景角色”后，才替换 `PlayerRoot/CharacterVisual` 中的正式角色。
- `WASD`：移动。
- `Left Shift`：奔跑。
- `Space`：跳跃。
- `Q / E`：拉近/拉远俯视跟随相机。

当前场景采用与旧 CCCCC `七物理部件换装实验.unity` 相同的 Play Mode 解耦结构：

```text
DDDDDSevenPartWardrobeUI
→ DDDDDSevenPartTPosePreview
→ DDDDDSevenPartWardrobeProcessor
→ DDDDDSevenPartAssembler
```

协议和网格处理仍完全使用 DDDDD：颈 24、腰 72、左右腕和左右踝各 64 点，并始终执行来源 BindPose 到主体 BindPose 的转换。没有调用旧 CCCCC Wrist40 组装器。

面板底部会实时显示合并网格最低世界 Y、左右脚骨世界 Y 和地面 Y。网格最低点接近 `0` 表示鞋底总体贴地；左右脚骨高度用于区分正常步行动画抬脚与整个人物悬空。

地面 `Ground_保留地面` 不得删除，否则角色会下坠并干扰脚部检查。

当前七组件场景唯一的 DDDDD 外部运行资源依赖是：

```text
Assets/CCCCC/CharacterController/SimpleLocomotion.controller
```

它提供 Idle、Run、Jump 等测试动作。雾效、后处理和其他 CCCCC Shader 插件不是换装依赖；七组件场景中的旧 Tfog 演示对象已禁用并解除脚本/材质引用。

## 输入标准

- 两套服装各 7 个蒙皮 FBX，共 14 个文件。
- 每个部件只包含一个启用的 `SkinnedMeshRenderer`。
- 所有部件使用可按名称映射的 Mixamo 骨架。
- FBX 导入比例为 1，根节点缩放为 1。
- 接缝身份写入 Unity UV2：X=Role，Y=1 开始的循环 ID。
- 颈部 24 点，腰部 72 点，左右手腕各 64 点，左右脚踝各 64 点。

## 运行时算法

应用换装时才进行完整处理：

```text
来源 BindPose 转换到初始主体骨架
→ 六个接缝闭环循环匹配
→ 手脚受限刚体位置/方向追踪
→ 边界吸附与过渡带平滑
→ 法线、切线和权重同步
→ 七部件合并成一个 SkinnedMeshRenderer
→ 仅保留初始主体的一套 Mixamo/Humanoid 骨架与 Avatar
```

当前不会创建桥接三角面；两侧边界保持各自拓扑顶点，但位置、法线、切线和骨骼权重被同步，最后由一个蒙皮渲染器统一绘制。

构建完成后会立即释放七份中间网格；替换、失败、取消或退出时会释放运行时生成的合并网格，避免反复换装堆积动态 Mesh。

## 当前验证状态（2026-09-10）

- Blender 3.6：14/14 部件结构检查通过。
- 未蒙皮或非归一化骨骼权重点：0。
- Blender 源 UV2 Role/ID：全部连续且唯一；Unity 导入拆点副本只有在同 ID 顶点位置离散不超过 `0.0001 m` 时才允许。
- `11111`、`22222`、`12121`、`22212`：Unity 实际运行与截图通过。
- 第二套模型的 FBX BindPose 差异已处理，不再发生四肢拉长、坍塌或爆炸。
- 统一到初始主体骨架后的 24 种接缝配对已离线检查，全部低于 0.12 m 保护阈值。
- 离线模拟 Unity 最终映射的 32 种逻辑组合为 `32/32 PASS`，最差项是颈部 `0.075204901 m`。
- Unity `Tools → DDDDD → 完整预检七组件资源` 真导入检查为 `14/14 PASS`；同 ID 导入拆点的最大位置离散为 `0.0 m`。
- Unity Play Mode 全 32 组合真构建为 `32/32 PASS`；耗时 `290–457 ms`，平均 `348.56 ms`。
- CCCCC Play Mode 架构移植后的 DDDDD 处理器再次完成 `32/32 PASS`；每个组合最终网格左右各有 15 根实际参与蒙皮的手指骨。
- 搭配规则 `WAIST_T1_P2` 已启用：命中 `Top1 + Pants2` 的 8 个组合会对久经沙场裤子 Waist72 邻近两圈及接缝几何带执行最大 `10 mm` 径向内收；算法会覆盖 UV/法线分裂产生的碎片网格岛和独立腰带配饰，其他 24 个组合不执行搭配形变。
- 启用规则后的 Unity Play Mode 回归为 `32/32 PASS`；8 个命中组合均报告 `搭配修正=0.010000m`，其余 24 个组合为默认尺寸。
- 按 `C` 打开的换装界面会直接显示当前组合命中的尺寸规则，预览与正式应用共用同一解析结果。
- CCCCC 模式机器报告：`Assets/DDDDD/Validation/2026-09-10_DDDDD_CCCCC模式_32组合测试.tsv`。
- 32 组合机器报告：`Assets/DDDDD/Validation/2026-09-10_DDDDD_32组合测试.tsv`。
- `11111`、`22222`、`12121`、`22212` 已使用同步离屏相机重新生成完整全身截图，截图期间只临时关闭地面渲染器，地面 Collider 和场景对象保持不变。

详细报告位于 Git 仓库：

```text
Documentation/Reports/DDDDD_七组件五槽位_2026-09-10/
```
