# DDDDD 男女搭配修正规则

当前版本按性别隔离尺寸规则：

- `DDDDD_男女服装搭配修正表_v2.xlsx`：人工查看与编辑的总表，包含男性、女性两个独立规则区。
- `DDDDD_服装搭配修正表_v1.csv`：男性 Unity 导入源。
- `DDDDD_女性服装搭配修正表_v1.csv`：女性 Unity 导入源。
- `DDDDD_WardrobeAdjustmentTable.asset`：男性运行时尺寸表。
- `DDDDD_Female_WardrobeAdjustmentTable.asset`：女性运行时尺寸表。
- `DDDDD_Male_SeamRules_v2_1.csv`：男性颈部与左右腕接缝规则导入源。
- `DDDDD_Female_SeamRules_v2_1.csv`：女性颈部与左右腕接缝规则导入源。
- `DDDDD_Male_SeamRules_v2_2.csv`：男性 v2.2 接缝规则；男性手腕采用独立的 `20 mm` 过渡标准。
- `DDDDD_Female_SeamRules_v2_2.csv`：女性 v2.2 接缝规则；女性交叉颈部采用“上衣固定、头部刚体定位、颈根 15 mm 过渡”。
- `DDDDD_男女服装搭配修正规则_v2_2.xlsx`：人工查看用的 v2.2 男女分表，新增 `MeetingMode` 列。
- `DDDDD_SeamColorRules_v2_4.csv`：男女共用结构的接缝颜色规则表；导入时按 `Gender` 分发到两个运行时资产。
- `DDDDD_Male_T1_G2_WristColorSamples_v2_4.json`：男性初始上衣与久经沙场左右手腕的真实 UV 采样记录。
- `DDDDD_SeamColorRules_v2_5.csv`：v2.4 腕部规则加男女全部头部—上衣颈部颜色规则。
- `DDDDD_MaleFemale_NeckColorSamples_v2_5.json`：男女四种头衣组合的真实 UV0 颈部采样记录。

CSV 的 `Gender` 列必须为 `Male` 或 `Female`，一个 CSV 只允许包含一种性别。Editor 菜单 `Tools/DDDDD/导入服装搭配修正 CSV` 会按该列自动选择目标 `.asset`。批处理入口会同时导入男女两份 CSV。

运行时先由 C 键换装菜单选择性别，再选择头部、上衣、手套、裤子和鞋子。处理器只读取当前性别的骨架、服装列表与尺寸表；若性别和尺寸表不一致，会阻止构建，避免男性规则误用于女性模型。

男性表继续启用 `Top1 + Pants2`：初始上衣搭配久经沙场裤子时，裤腰径向内收 `10 mm`，影响 Waist72 邻近 `2` 圈。女性表目前四种上下装组合均为默认不形变，等待女装导入 Unity 后再按实际穿模情况填写。

从 v2.1 开始，接缝协议仍由 Unity 基础组装器执行，但参数由同一份男女分表资产中的 `seamRules` 决定。匹配键为性别、接缝类型和相邻服装来源；未配置的腰部与脚踝继续使用兼容回退算法。

接缝规则可设置 `AuthoredIds`、`Adaptive` 或 `Forced` 映射模式。`ForcedShift` 与 `ForcedReverse` 用于已经实测确认的特定服装组合；追踪、过渡、平滑和平面化参数也逐行存储，不再共用一个全局阈值。使用 `Tools/DDDDD/Import Seam Rules CSV` 导入接缝 CSV。

v2.2 新增 `MeetingMode`：

- `FirstPartAnchor`：第一部件固定，第二部件向第一部件闭合。男性手腕与已验证的女性手腕使用此模式。
- `SecondPartAnchor`：第二部件固定，第一部件向第二部件闭合。女性交叉颈部使用此模式，因此上衣保持不动、头部对齐上衣。
- `SymmetricMidpoint`：双方在中点闭合。当前男女正式规则未启用，仅保留为后续特殊配对选项。

CSV 匹配键是 `Gender + Seam + FirstOutfit + SecondOutfit`。运行时缓存键包含 `MeetingMode` 以及全部接缝参数，修改某一性别的表不会复用另一性别或旧参数生成的缓存角色。

## v2.4 接缝颜色规则

颜色表字段为：`Gender + Seam + FirstOutfit + SecondOutfit + SourceLinearRGB + TargetLinearRGB + TransitionRings + Strength`。男女字段完全一致，便于以后分别采样；未验证的规则必须保留 `Enabled=false`。

当前启用范围只有：

- `Male / LeftWrist / Top1 / Gloves2`
- `Male / RightWrist / Top1 / Gloves2`

女性的两条同位置记录是预留位，不参与运行时匹配。`Tools/DDDDD/Import Seam Color Rules CSV` 可单独导入；完整批处理导入会在尺寸表和几何接缝表之后自动导入颜色表。

运行时不会改 UV 或贴图文件。它在手部接缝向内的拓扑圈写入顶点色：RGB 是线性颜色倍率，A 是从接缝向外衰减的权重。只有命中规则的手部 SubMesh 改用 `*_接缝颜色.mat`；其余部件保持原 URP/Lit。组合缓存键包含颜色样本、圈数与强度，因此修改表格后不会命中旧组合缓存。

## v2.5 男女颈部颜色规则

v2.5 保留 v2.4 的男性腕部规则，并为男性、女性分别增加四条 `Neck` 规则。匹配键为 `HeadOutfit + TopOutfit`。Role 1 的头部接缝作为目标肤色，Role 2 的上衣颈口作为修补侧；运行时在上衣颈口向内 3 圈写入颜色倍率，不改变脸部顶点色。

命中 `Neck` 后，上衣 SubMesh 使用该套服装的 `*_接缝颜色.mat`。头部继续使用原材质。这样能缩小颈部与身体的肤色差，同时避免整张脸被上衣贴图颜色反向污染。完整导入入口仍为 `ImportDefaultForBatch()`，单独导入入口仍为 `Tools/DDDDD/Import Seam Color Rules CSV`。
