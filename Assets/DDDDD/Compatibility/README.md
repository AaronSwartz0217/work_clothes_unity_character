# DDDDD 男女搭配修正规则

当前版本按性别隔离尺寸规则：

- `DDDDD_男女服装搭配修正表_v2.xlsx`：人工查看与编辑的总表，包含男性、女性两个独立规则区。
- `DDDDD_服装搭配修正表_v1.csv`：男性 Unity 导入源。
- `DDDDD_女性服装搭配修正表_v1.csv`：女性 Unity 导入源。
- `DDDDD_WardrobeAdjustmentTable.asset`：男性运行时尺寸表。
- `DDDDD_Female_WardrobeAdjustmentTable.asset`：女性运行时尺寸表。
- `DDDDD_Male_SeamRules_v2_1.csv`：男性颈部与左右腕接缝规则导入源。
- `DDDDD_Female_SeamRules_v2_1.csv`：女性颈部与左右腕接缝规则导入源。

CSV 的 `Gender` 列必须为 `Male` 或 `Female`，一个 CSV 只允许包含一种性别。Editor 菜单 `Tools/DDDDD/导入服装搭配修正 CSV` 会按该列自动选择目标 `.asset`。批处理入口会同时导入男女两份 CSV。

运行时先由 C 键换装菜单选择性别，再选择头部、上衣、手套、裤子和鞋子。处理器只读取当前性别的骨架、服装列表与尺寸表；若性别和尺寸表不一致，会阻止构建，避免男性规则误用于女性模型。

男性表继续启用 `Top1 + Pants2`：初始上衣搭配久经沙场裤子时，裤腰径向内收 `10 mm`，影响 Waist72 邻近 `2` 圈。女性表目前四种上下装组合均为默认不形变，等待女装导入 Unity 后再按实际穿模情况填写。

从 v2.1 开始，接缝协议仍由 Unity 基础组装器执行，但参数由同一份男女分表资产中的 `seamRules` 决定。匹配键为性别、接缝类型和相邻服装来源；未配置的腰部与脚踝继续使用兼容回退算法。

接缝规则可设置 `AuthoredIds`、`Adaptive` 或 `Forced` 映射模式。`ForcedShift` 与 `ForcedReverse` 用于已经实测确认的特定服装组合；追踪、过渡、平滑和平面化参数也逐行存储，不再共用一个全局阈值。使用 `Tools/DDDDD/Import Seam Rules CSV` 导入接缝 CSV。
