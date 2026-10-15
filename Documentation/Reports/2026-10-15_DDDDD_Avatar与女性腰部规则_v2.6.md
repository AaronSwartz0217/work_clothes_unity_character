# DDDDD Avatar 完整映射与女性腰部规则 v2.6

日期：2026-10-15（Asia/Shanghai）

## 本次更新

1. 将 `My projec/Assets/DDDDD` 当前稳定资源同步到版本库，继续保持 DDDDD 单文件夹迁移边界。
2. 统一男女 28 个七组件 FBX 的 Humanoid Avatar 映射：
   - Human 映射：52
   - 手指映射：30
   - 运行时合成结果：65 Bones / 65 BindPoses
3. 新增 `DDDDDHumanoidAvatarRepair` 编辑器修复与验证工具，并在运行时装配器中增加 Avatar 完整性检查。
4. 补齐 DDDDD 自包含测试所需动画、控制器、迁移说明和验证记录。
5. 女性配置表从 2.5 更新为 2.6，新增 `SEAM_WAIST_T2_P1_PULL_DOWN`：
   - 匹配：女运动上衣 T2 + 女初始裤子 P1；
   - 锚点：女初始裤腰；
   - 移动侧：女运动上衣腰部边界；
   - 过渡：SpatialRadius 35 mm；
   - 平滑：2 圈；
   - 生效范围：预览与正式应用。

## 设计原因

旧的腰部默认规则以第一部件（上衣）为锚点，会把裤腰向较短的运动上衣拉高，导致裤子出现明显纵向拉伸。新规则仅针对 T2/P1 组合改为第二部件（裤子）锚定，让上衣边界向下贴合裤腰，并把变形限制在腰部局部过渡带。

## 验证状态

- 配置资源 GUID 保持不变，测试场景仍引用女性独立配置表。
- 男女标准组合真实运行时构建已验证 Avatar 为 52/30，合并网格为 65 Bones / 65 BindPoses。
- 女性 T2/P1 规则的序列化字段、组合筛选、预览/正式应用开关已核对。
- 腰部最终视觉幅度需在 Unity 场景中由人工确认；若需要更柔和或更集中，只调整 `transitionRadiusMillimeters`，不应移动裤子主体。

## 可视化配置快照

已在 2026-10-15 重新生成 `Assets/DDDDD/Compatibility/DDDDD_男女服装搭配修正规则_v2_2.xlsx`，文件名与 `.meta` GUID 保持不变，以便覆盖旧快照而不破坏 Unity 引用。

- 数据源：男性 `DDDDD_WardrobeAdjustmentTable.asset` v2.5、女性 `DDDDD_Female_WardrobeAdjustmentTable.asset` v2.6。
- 男性：4 条尺寸规则 + 12 条接缝规则，共 16 条，启用 13 条。
- 女性：4 条尺寸规则 + 13 条接缝规则，共 17 条，启用 13 条。
- 女性 T2/P1 的尺寸 Action 仍为 `None`；实际下拉明确记录在 `SEAM_WAIST_T2_P1_PULL_DOWN` 接缝行中。
- 男性后来修订的 H1/T2、H2/T1 颈部以及左右腕参数已按当前运行时资产整体刷新，不再保留旧 v2.1 快照值。
- 已重新导入工作簿并逐页渲染检查 7 个页签，未新增或删除页签。

## 迁移范围

所有运行资源均位于 `Assets/DDDDD`。本次提交不包含仓库中既有的 CCCCC 实验 FBX 改动或临时备份目录。
